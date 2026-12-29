using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Zetta3D.Editor.Agent
{
    /// <summary>
    /// Drives the Unity Agent conversation (see the Unity agent protocol): sends a turn,
    /// streams the reply, runs the client tools the server hands back — with the user's approval
    /// where it is needed — waits out compilation and the domain reload that follows a new script,
    /// and resumes the turn with the results. Everything it needs to resume lives in
    /// <see cref="AgentState"/>, so a reload in the middle is a pause, not a loss.
    /// </summary>
    [InitializeOnLoad]
    public static class AgentRuntime
    {
        const string ChatPath = "/unityAgent/chat";

        public static AgentState State => AgentState.instance;
        public static bool Busy => State.Phase != "idle";

        /// <summary>Raised on the main thread whenever the transcript or phase changes.</summary>
        public static event Action Changed;

        static CancellationTokenSource _stream;
        static int _reloadLocks;
        // Set once this domain starts work of its own: a phase seen after that is live, not left over from a reload.
        static bool _activeThisDomain;
        static readonly Dictionary<ChatItem, TaskCompletionSource<bool>> Approvals = new Dictionary<ChatItem, TaskCompletionSource<bool>>();
        static readonly Dictionary<ChatItem, TaskCompletionSource<List<AskAnswer>>> Questions = new Dictionary<ChatItem, TaskCompletionSource<List<AskAnswer>>>();
        // Bumped when a batch of tool calls starts or is cancelled: a call that finishes for a batch that is over sends nothing.
        static int _batch;

        static AgentRuntime()
        {
            ZettaJobs.Finished += OnJobFinished;
            Pipelines.RunFollower.RunFinished += OnPipelineRunFinished;
            Pipelines.RunFollower.RunNeedsUser += run => OnPipelineRunFinished(run, null);
            // Holds a reload cut short: nothing of this domain is running yet, so none is wanted.
            ReleaseAutoRefresh();
            EditorApplication.delayCall += ResumeAfterReload;
        }

        static void Notify() => Changed?.Invoke();

        // ─── Public API (the window calls these) ────────────────────────────────────

        public static void NewChat()
        {
            Stop(false);
            State.Reset();
            Notify();
        }

        public static void Send(string message, List<ToolImage> images = null, List<AgentDocument> documents = null)
        {
            message = (message ?? "").Trim();
            if (message.Length == 0 || !ZettaAuth.IsSignedIn) return;

            // Typing while the agent waits on tools: the server closes the pending calls itself.
            if (State.Phase is "tools" or "compiling") CancelPendingApprovals();
            if (State.Phase is "streaming" or "sending") return;
            State.Halted = false;

            // The bubble shows what the user typed; the blocks the agent reads (tags, inlined files) become a summary line.
            var (shown, extras) = ForDisplay(message);
            var summary = AttachedSummary(images, documents);
            State.Items.Add(new ChatItem
            {
                Kind = "user",
                Text = shown,
                Detail = string.Join(" · ", new[] { extras, summary }.Where(x => !string.IsNullOrEmpty(x))),
            });
            ClearPending();
            AgentChanges.BeginTurn();
            var body = Base();
            body["message"] = message;
            if (images is { Count: > 0 }) body["images"] = JArray.FromObject(images.Take(4));
            if (documents is { Count: > 0 })
                body["documents"] = new JArray(documents.Take(4).Select(d => new JObject { ["data"] = d.Data, ["mediaType"] = d.MediaType, ["name"] = d.Name }));
            _ = Stream(body);
        }

        static readonly System.Text.RegularExpressions.Regex MentionsBlock =
            new System.Text.RegularExpressions.Regex(@"\s*<mentions>(.*?)</mentions>", System.Text.RegularExpressions.RegexOptions.Singleline);
        static readonly System.Text.RegularExpressions.Regex FileBlock =
            new System.Text.RegularExpressions.Regex(@"\s*<attached_file name=""([^""]*)"">.*?</attached_file>", System.Text.RegularExpressions.RegexOptions.Singleline);
        static readonly System.Text.RegularExpressions.Regex PicturesNote =
            new System.Text.RegularExpressions.Regex(@"\s*\(Attached: [^)]*\)\s*$");

        /// <summary>A user message as the bubble shows it: the typed words, and a summary of tags and inlined files.</summary>
        public static (string text, string extras) ForDisplay(string message)
        {
            if (string.IsNullOrEmpty(message)) return (message, null);
            var extras = new List<string>();
            var text = MentionsBlock.Replace(message, m =>
            {
                // Each tag by its name: "@MainMenuController.cs", "@Player/Camera" → "@Camera".
                foreach (var line in m.Groups[1].Value.Split('\n'))
                {
                    // A library picture or model by its label: "Picture: red car", "Model: Crate".
                    var library = System.Text.RegularExpressions.Regex.Match(line, "^\\s*-\\s*library (picture|3D model)\\s+\"([^\"]+)\"");
                    if (library.Success)
                    {
                        extras.Add((library.Groups[1].Value == "picture" ? "Picture: " : "Model: ") + library.Groups[2].Value);
                        continue;
                    }
                    var tag = System.Text.RegularExpressions.Regex.Match(line, "^\\s*-\\s*(?:scene object|asset)\\s+\"([^\"]+)\"");
                    if (!tag.Success) continue;
                    var path = tag.Groups[1].Value;
                    extras.Add("@" + (path.Contains('/') ? path.Substring(path.LastIndexOf('/') + 1) : path));
                }
                return "";
            });
            text = FileBlock.Replace(text, m =>
            {
                extras.Add(m.Groups[1].Value);
                return "";
            });
            text = PicturesNote.Replace(text, "");
            return (text.Trim(), extras.Count == 0 ? null : string.Join(" · ", extras));
        }

        static string AttachedSummary(List<ToolImage> images, List<AgentDocument> documents)
        {
            var parts = new List<string>();
            if (images is { Count: > 0 }) parts.Add($"{images.Count} image{(images.Count > 1 ? "s" : "")}");
            if (documents is { Count: > 0 }) parts.Add($"{documents.Count} PDF{(documents.Count > 1 ? "s" : "")}");
            return parts.Count == 0 ? null : string.Join(" and ", parts) + " attached";
        }

        /// <summary>Answers a question card with the chosen option.</summary>
        public static void Answer(ChatItem question, string option)
        {
            question.Resolved = true;
            question.Detail = option;
            Send(option);
        }

        /// <summary>Answers an ask_user card (OK), or skips it when <paramref name="answers"/> is null.</summary>
        public static void SubmitAnswers(ChatItem card, List<AskAnswer> answers)
        {
            if (card.Resolved) return;
            card.Resolved = true;
            card.Status = answers == null ? "skipped" : "answered";
            card.AnswersJson = answers == null ? null : JsonConvert.SerializeObject(answers);
            if (Questions.TryGetValue(card, out var tcs))
            {
                Questions.Remove(card);
                tcs.TrySetResult(answers);
            }
            Notify();
        }

        public static void Resolve(ChatItem approval, bool allowed)
        {
            approval.Resolved = true;
            approval.Status = allowed ? "done" : "declined";
            if (Approvals.TryGetValue(approval, out var tcs))
            {
                Approvals.Remove(approval);
                tcs.TrySetResult(allowed);
            }
            Notify();
        }

        /// <summary>
        /// Stops the agent in whatever it is doing — replying, waiting on an approval, running tools or
        /// waiting for a compile — tells the server to end the turn, and holds everything until the user
        /// types again. <paramref name="byUser"/> false is a quiet cancel (switching chats).
        /// </summary>
        public static void Stop(bool byUser = true)
        {
            var wasBusy = Busy;
            var sessionId = State.SessionId;

            // Settle the state before anything that was waiting gets to run again: a batch released from an
            // approval card must find the turn halted and idle, not carry on and send a "declined" result.
            if (wasBusy && byUser)
            {
                State.Halted = true;
                State.QueuedEvents.Clear();
            }
            State.Phase = "idle";
            ClearPending();
            try
            {
                _stream?.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
            CancelPendingApprovals(byUser ? "stopped" : "declined");

            foreach (var item in State.Items)
                if (item.Kind is "step" or "agent" && item.Status is "running" or "waiting")
                    item.Status = "stopped";

            if (wasBusy && byUser)
            {
                var lastUser = State.Items.FindLastIndex(i => i.Kind == "user");
                var replied = State.Items.Skip(lastUser + 1).Any(i => i.Kind == "assistant" && !string.IsNullOrWhiteSpace(i.Text));
                State.Items.Add(new ChatItem { Kind = "notice", Text = replied ? "Stopped." : "Stopped before it replied." });
            }
            if (byUser) ShowChanges();
            FinishOpenText();
            ReleaseAutoRefresh();
            ReleaseReloadLocks();
            Notify();

            // The server ends the model's turn and closes any calls it is waiting on, so the next message starts clean.
            if (wasBusy && sessionId > 0)
                _ = StopOnServer(sessionId);
        }

        static async Task StopOnServer(long sessionId)
        {
            try
            {
                await ZettaHttp.PostAsync($"/unityAgent/sessions/{sessionId}/stop");
            }
            catch (ZettaApiException)
            {
                // An older server without the route, or nothing running: the next message closes pending calls anyway.
            }
        }

        /// <summary>Loads a stored conversation (and resumes it if the server is waiting on tools).</summary>
        public static async Task OpenSession(long id)
        {
            Stop(false);
            try
            {
                var json = await ZettaHttp.GetAsync($"/unityAgent/sessions/{id}");
                State.Reset();
                State.SessionId = id;
                State.SessionTitle = json["session"]?["title"]?.ToString();
                foreach (var item in json["transcript"] as JArray ?? new JArray())
                {
                    var role = item["role"]?.ToString();
                    if (role == "tool")
                        State.Items.Add(new ChatItem
                        {
                            Kind = "step",
                            ToolName = item["name"]?.ToString(),
                            ToolUseId = item["toolUseId"]?.ToString(),
                            Client = item["side"]?.ToString() == "client",
                            Status = item["isError"]?.Value<bool>() == true ? "error" : "done",
                            Text = item["summary"]?.ToString() ?? AgentLabels.ServerTool(item["name"]?.ToString()),
                            // A skill the conversation used comes back as the same "Using skill" row it had.
                            Skill = item["isError"]?.Value<bool>() == true
                                ? null
                                : AgentLabels.SkillOfSummary(item["name"]?.ToString(), item["summary"]?.ToString()),
                        });
                    else
                    {
                        var text = item["text"]?.ToString();
                        string extras = null;
                        if (role == "user") (text, extras) = ForDisplay(text);
                        State.Items.Add(new ChatItem { Kind = role == "event" ? "event" : role, Text = text, Detail = string.IsNullOrEmpty(extras) ? null : extras });
                    }
                }
                var awaiting = json["awaiting"]?.ToObject<List<ClientToolCall>>() ?? new List<ClientToolCall>();
                if (awaiting.Count > 0)
                {
                    State.Items.Add(new ChatItem { Kind = "notice", Text = "This conversation was waiting on the Editor. Carrying on…" });
                    State.PendingCallsJson = JsonConvert.SerializeObject(awaiting);
                    Notify();
                    await RunPendingTools();
                    return;
                }
            }
            catch (ZettaApiException e)
            {
                AddError(e.Message);
            }
            Notify();
        }

        // ─── Streaming ──────────────────────────────────────────────────────────────

        static JObject Base()
        {
            var project = ZettaProjectSettings.Instance;
            var body = new JObject
            {
                ["projectId"] = project.ProjectId,
                ["projectName"] = ZettaProjectSettings.ProjectName,
                ["tier"] = ZettaPrefs.AgentTier,
                ["adaptive"] = ZettaPrefs.AgentAdaptive,
                ["mode"] = ZettaPrefs.AgentMode,
                ["approval"] = ZettaPrefs.AgentFullAutonomy ? "auto" : "confirm_destructive",
            };
            // Sent only when the user turned subagents off: without it they are on, and a server from before the
            // switch refuses a field it does not know.
            if (!ZettaPrefs.AgentSubagents) body["subagents"] = false;
            // Model and thinking are each Auto on their own: "auto" here lets the server decide the thinking.
            body["thinking"] = ZettaPrefs.AgentThinking;
            // On the user's own key: the provider and model picked in the chat box (the key itself goes in a header).
            var model = AgentCatalog.OwnKeys ? AgentCatalog.ActiveModel : null;
            if (model != null)
            {
                body["provider"] = AgentCatalog.ActiveProvider.Key;
                body["model"] = model.Key;
                body["thinking"] = AgentCatalog.ThinkingFor(model, ZettaPrefs.AgentThinking);
            }
            if (State.SessionId > 0) body["sessionId"] = State.SessionId;
            try
            {
                var snapshot = UnityToolbox.Snapshot();
                if (snapshot != null && snapshot.ToString(Formatting.None).Length <= 60_000) body["editor"] = snapshot;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Zetta Agent] Could not describe the Editor: " + e.Message);
            }
            return body;
        }

        static async Task Stream(JObject body)
        {
            // Own keys chosen: never fall back to the Zetta account without saying so.
            var provider = body["provider"]?.ToString();
            if (AgentCatalog.OwnKeys && provider == null)
            {
                State.Phase = "idle";
                AddError("The agent is set to run on your own API keys, and none is saved. Add one in Preferences › Zetta 3D, or switch back to your Zetta account there.", "provider_key_missing");
                return;
            }
            var key = provider != null ? ZettaKeychain.Get(provider) : null;
            if (provider != null && string.IsNullOrEmpty(key))
            {
                State.Phase = "idle";
                AddError($"No API key is saved for {AgentCatalog.Provider(provider)?.Label ?? provider}. Add it in Preferences › Zetta 3D.", "provider_key_missing");
                return;
            }
            var headers = key != null ? new Dictionary<string, string> { ["X-Zetta-Provider-Key"] = key } : null;

            _activeThisDomain = true;
            State.Phase = body["toolResults"] != null ? "sending" : "streaming";
            // A new message is routed afresh: the last turn's model is not shown while this one's is decided.
            if (body["toolResults"] == null)
            {
                State.RouteLabel = State.RouteThinking = State.RouteReason = State.RouteSource = null;
                State.RouteThinkingAsked = body["thinking"]?.ToString();
            }
            Notify();
            _stream = new CancellationTokenSource();
            var cancel = _stream.Token;
            var awaiting = new List<string>();
            var calls = new List<ClientToolCall>();
            LockReload();
            try
            {
                await ZettaHttp.StreamAsync(ChatPath, body, evt => OnEvent(evt, calls, awaiting), cancel, headers);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (ZettaApiException e)
            {
                AddError(e.IsUnauthorized ? "Sign in to Zetta 3D to carry on." : e.Message);
            }
            catch (Exception e)
            {
                AddError("The agent stopped unexpectedly: " + e.Message);
            }
            finally
            {
                ReleaseReloadLocks();
                FinishOpenText();
                if (State.Phase is "streaming" or "sending") State.Phase = "idle";
                Notify();
            }

            if (cancel.IsCancellationRequested) return;
            if (awaiting.Count > 0)
            {
                // Keep the server's order; a call we somehow did not see still gets answered (as not run).
                var ordered = awaiting.Select(id => calls.FirstOrDefault(c => c.ToolUseId == id)
                                                   ?? new ClientToolCall { ToolUseId = id, Name = "unknown" }).ToList();
                State.PendingCallsJson = JsonConvert.SerializeObject(ordered);
                await RunPendingTools();
                return;
            }

            ShowChanges();
            DrainQueuedEvents();
        }

        /// <summary>
        /// The turn is over: what its tools changed goes under the reply as a card to review and undo — once per turn,
        /// and moved to the end if the turn carried on after an earlier card (an approval, a queued event).
        /// </summary>
        static void ShowChanges()
        {
            var turn = State.ChangeTurn;
            if (string.IsNullOrEmpty(turn) || !AgentChanges.Has(turn)) return;
            var card = State.Items.FirstOrDefault(i => i.Kind == "changes" && i.Detail == turn);
            if (card != null)
            {
                if (State.Items[State.Items.Count - 1] == card) return;
                State.Items.Remove(card);
            }
            State.Items.Add(new ChatItem { Kind = "changes", Detail = turn });
            Notify();
        }

        static void OnEvent(JObject evt, List<ClientToolCall> calls, List<string> awaiting)
        {
            var type = evt["type"]?.ToString();
            switch (type)
            {
                case "session":
                    State.SessionId = evt["sessionId"]?.Value<long>() ?? State.SessionId;
                    break;
                case "route":
                    // The model and thinking the server chose — Auto's pick, or the hand-picked one after the plan's
                    // ceiling. Shown beside the working indicator, not as a line in the conversation.
                    var route = evt["route"] as JObject;
                    State.RouteLabel = route?["label"]?.ToString();
                    State.RouteThinking = route?["thinking"]?.ToString();
                    State.RouteReason = route?["reason"]?.ToString();
                    State.RouteSource = route?["source"]?.ToString();
                    break;
                case "text":
                    AppendText(evt["text"]?.ToString() ?? "", evt["start"]?.Value<bool>() == true);
                    break;
                case "tool":
                    FinishOpenText();
                    var client = evt["side"]?.ToString() == "client";
                    State.Items.Add(new ChatItem
                    {
                        Kind = "step",
                        ToolName = evt["name"]?.ToString(),
                        ToolUseId = evt["toolUseId"]?.ToString(),
                        Client = client,
                        Status = client ? "waiting" : "running",
                        Text = client ? AgentLabels.Pending(evt["name"]?.ToString()) : AgentLabels.ServerTool(evt["name"]?.ToString()),
                        AgentId = evt["agent"]?.ToString(),
                    });
                    break;
                case "agent":
                {
                    // A subagent's row: made when it starts, kept up to date as it works, finished with its report.
                    var info = evt["agent"];
                    var agentId = info?["id"]?.ToString();
                    if (string.IsNullOrEmpty(agentId)) break;
                    var row = AgentRow(agentId);
                    if (row == null)
                    {
                        FinishOpenText();
                        row = new ChatItem { Kind = "agent", AgentId = agentId };
                        State.Items.Add(row);
                    }
                    row.Text = info["title"]?.ToString() ?? "Subagent";
                    row.ToolName = info["role"]?.ToString();
                    row.AgentTask = info["task"]?.ToString() ?? row.AgentTask;
                    row.Status = info["status"]?.ToString() ?? "running";
                    row.Steps = info["steps"]?.Value<int>() ?? row.Steps;
                    if (info["report"] != null) row.Detail = info["report"].ToString();
                    break;
                }
                case "agent_text":
                {
                    // What a subagent is saying as it works — shown in its row, never as the reply.
                    var row = AgentRow(evt["agent"]?.ToString());
                    if (row == null) break;
                    var said = evt["text"]?.ToString() ?? "";
                    row.Note = evt["start"]?.Value<bool>() == true ? said : (row.Note ?? "") + said;
                    if (row.Note.Length > 4000) row.Note = row.Note.Substring(row.Note.Length - 4000);
                    break;
                }
                case "tool_result":
                    var step = Step(evt["toolUseId"]?.ToString());
                    var isError = evt["isError"]?.Value<bool>() == true;
                    if (step != null)
                    {
                        step.Status = isError ? "error" : "done";
                        if (isError) step.Detail = Shorten(evt["content"]?.ToString(), 240);
                        // "SKILL: System Creator\n…" — the step becomes the skill the agent took up, shown as such.
                        else if (step.ToolName == "use_skill" && AgentLabels.SkillTitle(evt["content"]?.ToString()) is { } title)
                        {
                            step.Skill = title;
                            step.Text = $"Using skill · {title}";
                        }
                    }
                    var imageUrl = evt["imageUrl"]?.ToString();
                    if (!string.IsNullOrEmpty(imageUrl))
                    {
                        var imageId = evt["imageId"]?.Value<long>() ?? 0;
                        if (imageId > 0) State.RememberImage(imageId, imageUrl);
                        State.Items.Add(new ChatItem { Kind = "image", ImageUrl = imageUrl, ImageId = imageId, Text = imageId > 0 ? $"Image #{imageId}" : "Image" });
                    }
                    break;
                case "client_tool":
                    var call = evt.ToObject<ClientToolCall>();
                    if (call != null)
                    {
                        call.Input ??= new JObject();
                        calls.Add(call);
                        var existing = Step(call.ToolUseId);
                        if (existing == null)
                        {
                            existing = new ChatItem { Kind = "step", ToolName = call.Name, ToolUseId = call.ToolUseId, Client = true };
                            State.Items.Add(existing);
                        }
                        existing.Status = "waiting";
                        existing.Text = SafeDescribe(call);
                        existing.Skill = AgentLabels.ProjectSkillRead(call.Name, call.Input);
                        if (!string.IsNullOrEmpty(call.Agent)) existing.AgentId = call.Agent;
                    }
                    break;
                case "memory":
                    var memory = evt["memory"];
                    State.Items.Add(new ChatItem
                    {
                        Kind = "memory",
                        Text = memory?["text"]?.ToString(),
                        Detail = memory?["action"]?.ToString() == "forgotten" ? "Forgot" : memory?["scope"]?.ToString() == "global" ? "Remembered (all projects)" : "Remembered (this project)",
                        ImageId = memory?["id"]?.Value<long>() ?? 0,
                    });
                    break;
                case "brief":
                    State.Items.Add(new ChatItem { Kind = "event", Text = "Updated the project brief." });
                    break;
                case "question":
                    var q = evt["question"];
                    State.Items.Add(new ChatItem
                    {
                        Kind = "question",
                        Text = q?["question"]?.ToString(),
                        Options = (q?["options"] as JArray ?? new JArray()).Select(o => o["label"]?.ToString()).Where(s => s != null).ToList(),
                    });
                    break;
                case "done":
                    State.TokensThisSession += evt["tokens"]?.Value<int>() ?? 0;
                    var charged = evt["charged"]?.Type == JTokenType.Integer ? evt["charged"].Value<long>() : 0;
                    State.ChargedThisSession += charged;
                    // The header's AI credits, live: what the server says is left — or, from a server that does not
                    // say, what was left less what this request cost. Neither moves on the user's own API key.
                    if (evt["aiTokens"]?.Type == JTokenType.Integer) ZettaAuth.SetAiTokens(evt["aiTokens"].Value<long>());
                    else ZettaAuth.SpendAiTokens(charged);
                    if (evt["stopped"]?.Value<bool>() == true) State.Halted = true;
                    foreach (var id in evt["awaiting"] as JArray ?? new JArray()) awaiting.Add(id.ToString());
                    break;
                case "error":
                    AddError(evt["message"]?.ToString() ?? "The agent could not finish.", evt["code"]?.ToString());
                    break;
            }
            Notify();
        }

        static ChatItem _openText;

        static void AppendText(string text, bool start)
        {
            if (_openText == null || !State.Items.Contains(_openText))
            {
                _openText = new ChatItem { Kind = "assistant", Text = "" };
                State.Items.Add(_openText);
            }
            else if (start && _openText.Text.Length > 0) _openText.Text += "\n\n";
            _openText.Text += text;
        }

        static void FinishOpenText() => _openText = null;

        static ChatItem Step(string toolUseId) =>
            string.IsNullOrEmpty(toolUseId) ? null : State.Items.LastOrDefault(i => i.Kind == "step" && i.ToolUseId == toolUseId);

        /// <summary>The row of a subagent, by its id.</summary>
        static ChatItem AgentRow(string agentId) =>
            string.IsNullOrEmpty(agentId) ? null : State.Items.LastOrDefault(i => i.Kind == "agent" && i.AgentId == agentId);

        // ─── Client tools ───────────────────────────────────────────────────────────

        static async Task RunPendingTools()
        {
            _activeThisDomain = true;
            State.Phase = "tools";
            Notify();
            var batch = ++_batch;
            var calls = JsonConvert.DeserializeObject<List<ClientToolCall>>(State.PendingCallsJson) ?? new List<ClientToolCall>();
            var results = JsonConvert.DeserializeObject<List<ToolResult>>(State.PendingResultsJson) ?? new List<ToolResult>();
            var context = new ToolRunContext
            {
                SessionId = State.SessionId,
                Confirm = Ask,
                Status = line =>
                {
                    var running = State.Items.LastOrDefault(i => i.Kind == "step" && i.Status == "running");
                    if (running != null) running.Detail = line;
                    Notify();
                },
                ImageUrl = State.ImageUrl,
            };
            context.AskUser = request => AskUser(request, context.ToolUseId);

            LockReload();
            HoldAutoRefresh();
            try
            {
                for (var i = results.Count; i < calls.Count; i++)
                {
                    if (State.Phase != "tools") return; // the user stopped or sent a new message
                    var call = calls[i];
                    var step = Step(call.ToolUseId) ?? AddStep(call);
                    ToolResult result;

                    if (NeedsApproval(call))
                    {
                        step.Status = "waiting";
                        Notify();
                        var allowed = await Ask(new ApprovalRequest
                        {
                            Kind = call.Effect,
                            // A subagent's call says whose it is: the user approves something the lead never showed them.
                            Title = AgentRow(call.Agent) is { } asking ? $"{asking.Text} — {SafeDescribe(call)}" : SafeDescribe(call),
                            Detail = SafeSummarize(call),
                            Reasons = call.Review?.Reasons ?? new List<string>(),
                            ConfirmLabel = call.Effect == "destructive" ? "Delete" : "Allow",
                        });
                        if (State.Phase != "tools") return;
                        if (!allowed)
                        {
                            step.Status = "declined";
                            results.Add(new ToolResult { ToolUseId = call.ToolUseId, IsError = true, Content = "The user declined this action. Ask what they would like instead, or continue without it." });
                            Save(results);
                            continue;
                        }
                    }

                    step.Status = call.Name == "ask_user" ? "waiting" : "running";
                    context.ToolUseId = call.ToolUseId;
                    Notify();
                    // What the tool writes, deletes or changes in the scene is recorded, so the turn can be undone.
                    AgentChanges.Recording = true;
                    try
                    {
                        result = UnityToolbox.Has(call.Name)
                            ? await UnityToolbox.RunAsync(call, context)
                            : ToolResult.Error($"This version of the Zetta 3D package does not have the tool '{call.Name}'. Update the package, or do it another way.");
                    }
                    catch (Exception e)
                    {
                        result = ToolResult.Error($"{call.Name} failed: {e.Message}");
                    }
                    finally
                    {
                        AgentChanges.Recording = false;
                    }
                    // Stopped, or a new message took over, while the tool waited (on the user, a download…).
                    if (batch != _batch || State.Phase != "tools") return;
                    result.ToolUseId = call.ToolUseId;
                    step.Status = result.IsError ? "error" : "done";
                    if (result.ShowImageId > 0)
                    {
                        // A picture the tool made (edit_image, compose_images…): drawn like a generate_image result.
                        if (!string.IsNullOrEmpty(result.ShowImageUrl)) State.RememberImage(result.ShowImageId, result.ShowImageUrl);
                        State.Items.Add(new ChatItem { Kind = "image", ImageUrl = result.ShowImageUrl, ImageId = result.ShowImageId, Text = $"Image #{result.ShowImageId}" });
                    }
                    step.Detail = result.IsError ? Shorten(result.Content, 240) : step.Detail;
                    if (result.WroteScripts) State.LastScriptResult = results.Count;
                    results.Add(result);
                    Save(results);
                    Notify();
                }
            }
            finally
            {
                ReleaseAutoRefresh();
                ReleaseReloadLocks();
            }

            // Stopped (or a new message took over) while the batch ran: nothing is sent on.
            if (State.Phase != "tools" || State.Halted) return;

            if (State.LastScriptResult >= 0)
            {
                State.Phase = "compiling";
                State.Items.Add(new ChatItem { Kind = "notice", Text = "Compiling scripts…" });
                Notify();
                CompileWait.Start();
                // If the new scripts compile, Unity reloads the domain here; ResumeAfterReload picks it up.
                if (await WaitForCompilation(expectCompile: true)) await FinishCompileAndSend();
                return;
            }

            await SendResults();
        }

        static ChatItem AddStep(ClientToolCall call)
        {
            var step = new ChatItem
            {
                Kind = "step", ToolName = call.Name, ToolUseId = call.ToolUseId, Client = true, Text = SafeDescribe(call), AgentId = call.Agent,
                // Reading an installed skill's SKILL.md is the agent taking that skill up.
                Skill = AgentLabels.ProjectSkillRead(call.Name, call.Input),
            };
            State.Items.Add(step);
            return step;
        }

        static bool NeedsApproval(ClientToolCall call)
        {
            // Full autonomy: nothing waits on the user — not even a call the pre-flight check flagged.
            if (ZettaPrefs.AgentFullAutonomy) return false;
            var approval = ZettaPrefs.AgentApproval == "confirm_all" ? "confirm_destructive" : ZettaPrefs.AgentApproval;
            var flagged = call.Review?.Confirm == true;

            // These manage_pipeline_run actions show their own card (credits or cancel); asking here too would ask twice.
            if (call.Name == "manage_pipeline_run" && !flagged &&
                call.Input?["action"]?.ToString() is "cancel" or "run_waiting" or "run_step" or "retry_step" or "set_mode")
                return false;

            switch (call.Effect)
            {
                case "generate":
                    return false; // the tool shows its own credit card through ctx.Confirm
                case "destructive":
                    return approval != "auto" || flagged;
                case "write":
                    return approval == "confirm_all" || flagged;
                default:
                    return flagged;
            }
        }

        static Task<bool> Ask(ApprovalRequest request)
        {
            if (ZettaPrefs.AgentFullAutonomy)
            {
                // The user chose full autonomy: approve it for them, and leave a line saying so (and what it cost).
                State.Items.Add(new ChatItem
                {
                    Kind = "event",
                    Text = "Approved automatically · " + request.Title + (request.Credits is > 0 ? $" · {request.Credits} credits" : ""),
                });
                Notify();
                return Task.FromResult(true);
            }

            var item = new ChatItem
            {
                Kind = "approval",
                Text = request.Title,
                Detail = request.Detail,
                ApprovalKind = request.Kind,
                Credits = request.Credits,
                Options = new List<string> { request.ConfirmLabel ?? "Allow" },
            };
            if (request.Reasons is { Count: > 0 })
                item.Detail = "Why this needs a look: " + string.Join("; ", request.Reasons) + (string.IsNullOrEmpty(item.Detail) ? "" : "\n\n" + item.Detail);
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Approvals[item] = tcs;
            State.Items.Add(item);
            Notify();
            AgentPage.Reveal();
            return tcs.Task;
        }

        static Task<List<AskAnswer>> AskUser(AskRequest request, string toolUseId)
        {
            // After a reload the same call asks again: its card is still in the chat, so it is used, not doubled.
            var card = string.IsNullOrEmpty(toolUseId) ? null : State.Items.LastOrDefault(i => i.Kind == "ask" && !i.Resolved && i.ToolUseId == toolUseId);
            if (card == null)
            {
                card = new ChatItem
                {
                    Kind = "ask",
                    ToolUseId = toolUseId,
                    Text = request.Title,
                    QuestionsJson = JsonConvert.SerializeObject(request.Questions),
                };
                State.Items.Add(card);
            }
            var tcs = new TaskCompletionSource<List<AskAnswer>>(TaskCreationOptions.RunContinuationsAsynchronously);
            Questions[card] = tcs;
            Notify();
            AgentPage.Reveal();
            return tcs.Task;
        }

        /// <summary>
        /// Closes every open approval card as not allowed. The phase leaves "tools" FIRST, so the batch that
        /// was waiting on a card sees it has been superseded and sends nothing on.
        /// </summary>
        static void CancelPendingApprovals(string status = "declined")
        {
            if (State.Phase is "tools" or "compiling") State.Phase = "idle";
            _batch++;
            var asked = Questions.ToList();
            Questions.Clear();
            foreach (var pair in asked)
            {
                pair.Key.Resolved = true;
                pair.Key.Status = status == "stopped" ? "stopped" : "superseded";
                pair.Value.TrySetResult(null);
            }
            var open = Approvals.ToList();
            Approvals.Clear();
            foreach (var pair in open)
            {
                pair.Key.Resolved = true;
                pair.Key.Status = status;
                pair.Value.TrySetResult(false);
            }
        }

        static void Save(List<ToolResult> results) => State.PendingResultsJson = JsonConvert.SerializeObject(results);

        static void ClearPending()
        {
            State.PendingCallsJson = "[]";
            State.PendingResultsJson = "[]";
            State.LastScriptResult = -1;
        }

        /// <summary>
        /// Waits for the compile (and the reload after it) while the chat is still waiting on it — see CompileWait. False
        /// when the user stopped, or sent a new message, meanwhile.
        /// </summary>
        static async Task<bool> WaitForCompilation(bool expectCompile = false)
        {
            ChatItem slowNotice = null;
            var settled = await CompileWait.UntilSettled(
                () => State.Phase == "compiling" && !State.Halted,
                line =>
                {
                    slowNotice = new ChatItem { Kind = "notice", Text = line };
                    State.Items.Add(slowNotice);
                    Notify();
                },
                expectCompile: expectCompile);
            // Done after all: the hint has served its turn.
            if (slowNotice != null && settled && State.Items.Remove(slowNotice)) Notify();
            return settled && State.Phase == "compiling";
        }

        static async void ResumeAfterReload()
        {
            if (_activeThisDomain || State.Halted) return;
            if (State.Phase == "compiling")
            {
                if (await WaitForCompilation()) await FinishCompileAndSend();
            }
            else if (State.Phase is "streaming" or "sending")
            {
                // A reload cut a stream (e.g. the user entered Play Mode with reload on). The server kept the turn.
                State.Phase = "idle";
                State.Items.Add(new ChatItem { Kind = "notice", Text = "The Editor reloaded while the agent was replying. Reopen this chat from the history to see where it got to." });
                Notify();
            }
            else if (State.Phase == "tools")
            {
                // Tools were interrupted by a reload we did not expect; carry on from the last finished one.
                await RunPendingTools();
            }
        }

        static async Task FinishCompileAndSend()
        {
            var results = JsonConvert.DeserializeObject<List<ToolResult>>(State.PendingResultsJson) ?? new List<ToolResult>();
            var errors = UnityToolbox.LastCompileErrors();
            var report = errors.Count == 0
                ? "Compiled OK."
                : "Compile errors:\n" + string.Join("\n", errors.Take(20).Select(e => $"{e.file}({e.line}): {e.message}"));
            var index = State.LastScriptResult;
            if (index >= 0 && index < results.Count)
                results[index].Content = ToolResult.Truncate(results[index].Content + "\n\n" + report);
            Save(results);
            var notice = State.Items.LastOrDefault(i => i.Kind == "notice" && i.Text == "Compiling scripts…");
            if (notice != null) notice.Text = errors.Count == 0 ? "Scripts compiled." : $"Scripts have {errors.Count} compile error{(errors.Count > 1 ? "s" : "")} — the agent will fix them.";
            State.LastScriptResult = -1;
            await SendResults();
        }

        static async Task SendResults()
        {
            var calls = JsonConvert.DeserializeObject<List<ClientToolCall>>(State.PendingCallsJson) ?? new List<ClientToolCall>();
            var results = JsonConvert.DeserializeObject<List<ToolResult>>(State.PendingResultsJson) ?? new List<ToolResult>();
            if (calls.Count == 0) return;
            var body = Base();
            body["toolResults"] = JArray.FromObject(results, JsonSerializer.Create(ZettaHttp.Json));
            ClearPending();
            await Stream(body);
        }

        // ─── App events ─────────────────────────────────────────────────────────────

        static void OnJobFinished(ZettaJobs.Job job)
        {
            if (job.Source != "agent" || job.AgentSessionId != State.SessionId || State.SessionId == 0) return;
            var evt = new JObject { ["kind"] = "job_finished", ["generationId"] = job.Id, ["status"] = job.Status };
            if (!string.IsNullOrEmpty(job.ImportedPath)) evt["importedPath"] = job.ImportedPath;
            State.Items.Add(new ChatItem
            {
                Kind = "event",
                Text = job.Status == "success"
                    ? $"“{job.Label}” is ready" + (job.ImportedPath != null ? $" — imported to {job.ImportedPath}" : "")
                    : $"“{job.Label}” {job.Status}" + (job.Error != null ? $": {job.Error}" : ""),
            });
            // After Stop the agent does not pick the job up on its own; the line above still tells the user.
            if (!State.Halted) State.QueuedEvents.Add(evt.ToString(Formatting.None));
            Notify();
            if (!Busy) DrainQueuedEvents();
        }

        /// <summary>
        /// A pipeline run the agent started (run_pipeline / manage_pipeline_run) finished, or stopped to wait for the
        /// user (a manual step, an isolate-parts review). The server re-reads the run and describes it to the model.
        /// </summary>
        static void OnPipelineRunFinished(Pipelines.PipelineRun run, IReadOnlyList<string> importedPaths)
        {
            if (run == null || State.SessionId == 0) return;
            if (Pipelines.RunFollower.AgentSessionIdOf(run.Id) != State.SessionId) return;
            var status = run.Status switch
            {
                Pipelines.RunStatuses.Done => "done",
                Pipelines.RunStatuses.Failed => "failed",
                Pipelines.RunStatuses.Cancelled => "cancelled",
                Pipelines.RunStatuses.Awaiting => "awaiting",
                _ => null,
            };
            if (status == null) return; // the protocol carries only these four; anything else is not an event

            var evt = new JObject { ["kind"] = "pipeline_run_finished", ["runId"] = run.Id, ["status"] = status };
            var paths = importedPaths?.Where(p => !string.IsNullOrEmpty(p)).Take(50).ToList();
            if (paths is { Count: > 0 }) evt["importedPaths"] = new JArray(paths);
            State.Items.Add(new ChatItem
            {
                Kind = "event",
                Text = status switch
                {
                    "done" => $"Pipeline run #{run.Id} finished" + (paths is { Count: > 0 } ? $" — {paths.Count} model(s) imported" : ""),
                    "awaiting" => $"Pipeline run #{run.Id} is waiting for you",
                    _ => $"Pipeline run #{run.Id} {status}",
                },
            });
            if (!State.Halted) State.QueuedEvents.Add(evt.ToString(Formatting.None));
            Notify();
            if (!Busy) DrainQueuedEvents();
        }

        static void DrainQueuedEvents()
        {
            if (Busy || State.Halted || State.QueuedEvents.Count == 0) return;
            var evt = JObject.Parse(State.QueuedEvents[0]);
            State.QueuedEvents.RemoveAt(0);
            var body = Base();
            body["event"] = evt;
            _ = Stream(body);
        }

        // ─── Helpers ────────────────────────────────────────────────────────────────

        static void LockReload()
        {
            EditorApplication.LockReloadAssemblies();
            _reloadLocks++;
        }

        static void ReleaseReloadLocks()
        {
            var held = _reloadLocks > 0;
            while (_reloadLocks > 0)
            {
                EditorApplication.UnlockReloadAssemblies();
                _reloadLocks--;
            }
            // A compile asked for while they were locked has not started: wake it, or Unity can sit on it until it next
            // gets focus (CompileWait). After this frame, so the code that unlocked can ask for its own compile first.
            if (held) EditorApplication.delayCall += CompileWait.Kick;
        }

        // While tools run, Unity does not refresh by itself: a script it noticed mid-batch would be a compile asked for
        // while reloads are locked (CompileWait). What the batch wrote is imported when it is over. The count is kept in
        // SessionState: Unity's own outlives a domain reload, and one left held would turn auto refresh off for good.
        const string RefreshHoldsKey = "Zetta3D.Agent.RefreshHolds";

        static void HoldAutoRefresh()
        {
            AssetDatabase.DisallowAutoRefresh();
            SessionState.SetInt(RefreshHoldsKey, SessionState.GetInt(RefreshHoldsKey, 0) + 1);
        }

        static void ReleaseAutoRefresh()
        {
            for (var held = SessionState.GetInt(RefreshHoldsKey, 0); held > 0; held--)
                AssetDatabase.AllowAutoRefresh();
            SessionState.EraseInt(RefreshHoldsKey);
        }

        /// <summary>An error in the conversation; `code` (a provider_* failure) lets the window offer Open settings.</summary>
        static void AddError(string message, string code = null)
        {
            FinishOpenText();
            State.Items.Add(new ChatItem { Kind = "error", Text = message, Detail = code });
            Notify();
        }

        /// <summary>A line in the conversation that is not the agent's — the window telling the user something.</summary>
        public static void Notice(string message)
        {
            State.Items.Add(new ChatItem { Kind = "notice", Text = message });
            Notify();
        }

        static string SafeDescribe(ClientToolCall call)
        {
            try
            {
                return UnityToolbox.Describe(call);
            }
            catch (Exception)
            {
                return AgentLabels.Pending(call.Name);
            }
        }

        static string SafeSummarize(ClientToolCall call)
        {
            try
            {
                return UnityToolbox.Summarize(call);
            }
            catch (Exception)
            {
                return call.Input?.ToString(Formatting.Indented);
            }
        }

        static string Shorten(string text, int max) =>
            string.IsNullOrEmpty(text) || text.Length <= max ? text : text.Substring(0, max - 1) + "…";
    }

    /// <summary>Plain-language labels for tool steps.</summary>
    public static class AgentLabels
    {
        public static string ServerTool(string name) => name switch
        {
            "remember" => "Remembering that",
            "forget" => "Forgetting that",
            "update_project_brief" => "Updating the project brief",
            "generate_image" => "Drawing a picture",
            "ask_options" => "Asking you to choose",
            "use_skill" => "Loading a skill",
            "delegate" => "Handing work to subagents",
            _ => name,
        };

        /// <summary>"SKILL: System Creator\n…" (use_skill's answer) → "System Creator"; null for anything else.</summary>
        public static string SkillTitle(string content)
        {
            if (string.IsNullOrEmpty(content) || !content.StartsWith("SKILL: ")) return null;
            var end = content.IndexOf('\n');
            var title = (end < 0 ? content.Substring(7) : content.Substring(7, end - 7)).Trim();
            return title.Length > 0 ? title : null;
        }

        static readonly System.Text.RegularExpressions.Regex ProjectSkillFile =
            new System.Text.RegularExpressions.Regex(@"^Assets/Zetta3D/Skills/([a-z][a-z0-9_-]{1,47})/SKILL\.md$");

        static readonly System.Text.RegularExpressions.Regex ProjectSkillFirstPage =
            new System.Text.RegularExpressions.Regex(@"^(Assets/Zetta3D/Skills/[^/\s]+/SKILL\.md) \(lines 1–");

        /// <summary>
        /// The installed skill a path is the playbook of — Assets/Zetta3D/Skills/&lt;name&gt;/SKILL.md — by its title
        /// (skill.json's name; the folder name when it has none, or is no longer installed). Null for any other path.
        /// </summary>
        public static string ProjectSkillTitle(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            var match = ProjectSkillFile.Match(path.Trim().Replace('\\', '/'));
            if (!match.Success) return null;
            var name = match.Groups[1].Value;
            var title = SkillTools.Find(name)?.Title;
            return string.IsNullOrWhiteSpace(title) ? name : title.Trim();
        }

        /// <summary>
        /// read_file of an installed skill's SKILL.md from its first line: the agent taking that skill up (the rules tell
        /// it to read the playbook before the job). A later page of the same file is the same skill, not a new one.
        /// </summary>
        public static string ProjectSkillRead(string toolName, JObject input)
        {
            if (toolName != "read_file" || input == null) return null;
            var start = input["startLine"];
            if (start != null && start.Type == JTokenType.Integer && start.Value<int>() > 1) return null;
            return ProjectSkillTitle(input["path"]?.ToString());
        }

        /// <summary>
        /// A reopened conversation's tool row, by the first line of its answer: "SKILL: &lt;title&gt;" for use_skill, and
        /// "Assets/Zetta3D/Skills/&lt;name&gt;/SKILL.md (lines 1–…" for the first page of a project skill. Null otherwise.
        /// </summary>
        public static string SkillOfSummary(string toolName, string summary)
        {
            if (toolName == "use_skill") return SkillTitle(summary);
            if (toolName != "read_file" || string.IsNullOrEmpty(summary)) return null;
            var match = ProjectSkillFirstPage.Match(summary);
            return match.Success ? ProjectSkillTitle(match.Groups[1].Value) : null;
        }

        public static string Pending(string name) => name switch
        {
            "system_sandbox" => "Setting up a sandbox scene",
            "play_test" => "Getting ready to play the scene",
            "capture_view" => "Looking at the scene",
            "scene_hierarchy" => "Reading the hierarchy",
            "write_file" => "Writing a file",
            "edit_file" => "Editing a file",
            "read_file" => "Reading a file",
            "generate_3d_model" => "Setting up a 3D model",
            "process_model" => "Setting up a model tool",
            "import_generation" => "Importing a model",
            "list_generations" => "Looking through your models",
            "list_images" => "Looking through your pictures",
            "edit_image" => "Editing a picture",
            "compose_images" => "Composing pictures",
            "use_picture_tool" => "Using a picture tool",
            "generate_image_with_references" => "Drawing a picture",
            "unity_project_info" => "Reading the project",
            "inspect_gameobject" => "Inspecting an object",
            "console_logs" => "Reading the console",
            "ask_user" => "Asking you",
            _ => name?.Replace('_', ' ') ?? "Working",
        };
    }
}
