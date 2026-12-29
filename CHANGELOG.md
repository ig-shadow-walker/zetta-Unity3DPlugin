# Changelog

## [1.2.1] - 2026-12-29

### Changed
- **AI credits instead of AI tokens.** The header now shows what the agent can still use as AI credits, as zetta3d.ai
  does: one AI credit is 15,000 AI tokens. It is the same balance in another unit, so nothing on your account changed.

## [1.2.0] - 2026-12-28

### Added
- **Garment cloth keeps to the body's real skin.** Less skin shows through a robe, a skirt or a coat where a knee, an
  elbow or a thigh bends, and belts, pouches and capes stay on top of the cloth beneath them far better, as in the
  preview on zetta3d.ai. It happens by itself on every character you import.
- **Skin Contact, a choice on the Zetta Garment Cloth component.** **Automatic** (Full, and Light on phones and
  tablets), **Full**, **Light** or **Off**. Full and Light take more time each frame: for a long robe on a recent Mac,
  about 4.5 ms in an IL2CPP build with Full, 3.7 ms with Light and under 2 ms with Off, which moves the cloth exactly
  as before. You can change it while the game plays, from a script too (`skinContact`).

### Changed
- **Characters set up before are brought up to date by themselves** when you open the project: what the cloth needs is
  added to their `<name>.cloth.asset` (2 to 3 MB each), and your scenes, prefabs and fabric values stay as they are.
  This needs the model and its `<name>.outfit.json` beside the asset; a character without them runs as it did before,
  and the Console says so.

## [1.1.1] - 2026-12-22

### Fixed
- **Hands stay out of garment cloth.** A hand resting on or swinging past a robe, a skirt or a coat no longer sinks
  into it: the cloth stays between the arm and the body, down to each finger, as it now does on zetta3d.ai. Sleeves,
  and a closed cloak worn over the arms, move as before. Characters already set up get this without being imported
  again.

## [1.1.0] - 2026-12-19

### Added
- Agent: **Character generation, built in.** Ask for a character and the agent follows the same playbook as Agent 3D
  on zetta3d.ai: a front, side and back design sheet and a 3D-model render; once you say to build it, a picture of
  each part (the body in an A-pose for rigging, the head, each item it holds); then a Generate card per part, the
  models arriving side by side in your scene. The concept is saved to `Assets/Characters/<Name>/Concept/`. Nothing
  to install, and it works with earlier versions of the plugin too.
- Agent: **you see when a skill is in use.** A skill the agent takes up now has a row of its own in the chat,
  **Using skill · <name>**, set apart from the steps around it — for the built-in skills and for the ones added to
  your project from **Skills**, which showed only as reading a file before. Reopened conversations show it too.

## [1.0.0] - 2026-12-19

### Added
- **Characters with garment cloth.** A character dressed in zetta3d.ai's Garment Physics tab imports with its cloth
  set up, moving as it does in the web preview: the plugin runs the same cloth as zetta3d.ai (the **Zetta Garment
  Cloth** component on the character), with the garment's fabric, the points held to the body, what you painted with
  the cloth brush, and the body's own shape to stay out of. From My Generations it happens by itself — the outfit's
  settings are saved beside the model as `<name>.outfit.json`, and the cloth made from them as `<name>.cloth.asset`.
  By hand, drop the GLB with its `<name>.outfit.json` beside it, and the cloth is set up when the model is put in a
  scene; **GameObject › Zetta 3D › Set Up Garment Cloth** does it on demand. A `<name>.unity-cloth.json` on its own
  still sets up Unity's Cloth component. Dressed characters always import as GLB, whatever the preferred format,
  since the cloth is read from it.
- Agent: **Skills.** Skills are playbooks for whole kinds of jobs, such as a save system, published online with
  their author, description and version, so new ones arrive without a plugin update. Click **Skills** in the chat
  box to see them all, and **Add to project** to download one into `Assets/Zetta3D/Skills/<name>/`. The agent
  follows the skills you add, and can also search for and add one itself before a bigger job. Added skills are
  plain-text files in your project (templates come as `.txt`, so nothing compiles) and go into version control with
  your game. **Update** appears when a newer version is out; **Open** and **Remove** are beside it. The list also
  opens in its own window from **Window › Zetta 3D › Agent Skills** or **⚙ › Skills…**.
- Agent: **the agent sees your HUD.** Pictures of the Game view — the ones the agent takes to check its work, and the
  one you attach from the chat — now include Screen Space - Overlay canvases: health bars, menus and touch controls
  were missing from them before, because Unity draws that kind of canvas onto the screen after the camera. Your
  canvases are not changed. UI Toolkit panels are not in these pictures yet.
- Agent: **play tests take a picture at the moment that matters.** A test script can log
  `[ZettaTest] CAPTURE: paused` and the agent gets a picture of the Game view right then, by name, instead of only
  pictures spread over the run. `[ZettaTest] CAPTURE 9x16: hud on a phone` pictures another screen shape, so a layout
  can be checked upright and wide without changing your Game view. Up to four pictures a test.

### Changed
- Generate 3D and Smart 3D open as on zetta3d.ai: **Enhance input image** and **Real-world scale** on, **Remove
  background** off. The same defaults for a new generate step in a pipeline.

### Fixed
- **FBX models come in with their textures.** An FBX from My Generations carries its pictures inside it, but Unity
  left them packed (and never reads roughness or metallic from an FBX), so the model came in untextured. The plugin
  now unpacks them into a `Textures` folder beside the model and makes the render pipeline's own Lit material
  (URP, HDRP or Built-in) in `Materials`, with colour, normal map, and metallic and roughness packed into one
  metallic-smoothness map — the model looks as it does on zetta3d.ai. For an FBX already in your project, select it
  and choose **Assets › Zetta 3D › Set Up FBX Materials**.
- **Garment cloth stays out of the body.** Unity's own cloth meets at most 16 capsules and pushes cloth out of one
  by its nearest side, so a knee lifting through a robe left the robe behind the leg. Garments now run on zetta3d.ai's
  own cloth, which keeps them out of the body's real shape and out by the side they came in by. Run **GameObject ›
  Zetta 3D › Set Up Garment Cloth** again on a character set up before: its Unity Cloth and capsule colliders are
  replaced.
- **Library pictures show again.** Thumbnails from Zetta N3, N2.5, Np1 and Np1.5 are WebP, which Unity can't read,
  so most tiles in My Generations (and the pickers, pipeline results and agent library) were empty grey squares.
  They're now fetched as PNG, sized for the tile. A model with no picture at all shows the icon of the job that made
  it, in that tool's colour, as on zetta3d.ai: an arrow for an upload, a shirt for a dressed character, scissors for
  a segmentation, a bone for a rig, a brush for AI texturing, and a box for an ordinary generation.

## [0.7.10] - 2026-12-09

### Added
- Agent: **your chats and your library on either side of the conversation**, as in Agent 3D on zetta3d.ai.
  **Chats** (left) lists your conversations in this project, with a search, and stays open beside the chat instead
  of folding over it; **Library** (right) shows your 3D models and pictures. Drag a model or picture onto the chat —
  or pick several and drag them together — and it's tagged in your message by its id, so the agent can edit it,
  build 3D from it, import, place or finish it without looking it up. Models also drop into the Scene view and the
  Hierarchy, and a model dragged from the 3D Studio's library onto the chat is tagged too. Both columns open and
  close from the toolbar and are remembered; in a narrow window they open over the chat.
- Agent: **the Image Studio's picture tools.** Ask the agent to cut out a sprite or prop, remove or replace one part of
  a picture, put it in a new scene, add lighting or a logo, make a transparent picture from words, split a picture
  into layers, turn it into a vector, upscale a texture to 2K, 4K or 8K, or give a picture another aspect ratio — on a
  picture in your project, one you attached, or one in your library. Each result is a new picture in your library,
  shown in the chat with **Save to project**; your project file is untouched until you save. Counted in pictures as
  on zetta3d.ai.
- Agent: **turn subagents off.** A new menu under the message box, beside the thinking level, says **Subagents**;
  pick **No subagents** and the agent does all of the work itself — exploring, reviewing, and the System Creator's
  testing too. It applies from your next message and is remembered. With it on, nothing changes: each subagent's
  model is still picked for its job. The same switch is in the **⋯** menu.
- **AI tokens in the header.** Beside your credits, on every tab, the window now shows the AI tokens left on your
  account (for example *1.84M AI tokens*; hover it for the exact number). It counts down as the agent works, after
  each step it sends, and turns amber when none are left. On your own API key it does not move.
- **Zetta N3 in Generate 3D**, our newest engine: sharper detail and 8K textures. On a paid plan it is the engine
  Generate 3D offers, and it opens on it; on a free plan Generate 3D runs on **Zetta N2**, with N3 shown beside it as
  the upgrade. N3 takes a prompt as it is — no picture is drawn first — a picture or several views; High or Ultra
  quality (up to 5,000,000 polygons with Ultra); Standard, Detailed or 8K textures; PBR; and a segmented mesh. New
  with it: **Leave out** (things the model should not make, when generating from a prompt alone) and **Upscale small
  pictures**. No low-poly quality or quads on N3. The agent can generate on `n3` and `n2` too; with no engine named it uses N3, or N2 on a free plan.
- Generate 3D: **Fast texture** in the advanced controls — the standard texture made faster, at a little less detail.
- **Free accounts get what they get on zetta3d.ai.** Generate 3D on **Zetta N2** from your free credits — text, a
  picture or all four views, High or Ultra, with your own polygon count. In Image Studio, your **10 free pictures**
  (generate, edit and compose, Flash at 1K), with how many are left under the button. The agent works while your free
  AI tokens last.

### Fixed
- Agent: **no more hanging on "Compiling scripts…"** until you clicked another app and came back to Unity. Unity
  could hold a compile the agent asked for while it was still working, and only pick it up when it got focus back.
  The agent now starts the compile itself once its step is over, and wakes it if Unity still sits on it. If a
  compile really does take long, the chat says so and what to do.
- Agent: **it stops after ten failed tries.** A fix it could not get right — a play test that kept failing, scripts
  that kept not compiling — could go round and round until your AI tokens ran out. Now, after seven failed tries it is
  told to step back and find the cause instead of trying the same thing again; after ten it stops and tells you what is
  still wrong, what it tried and what it would try next, and asks how to go on. A very long job also stops to check in
  with you, after sixty rounds with the Editor. Reply *carry on* — or with a hint — and it starts counting again. A
  subagent stops after six failed tries and reports back.

## [0.7.9] - 2026-12-06

### Added
- Agent: **the System Creator.** Ask for a gameplay system — *"create a telekinesis system"* — and the agent builds it
  on its own in a new sandbox scene (`Assets/Systems/<Name>/`), sets that scene up to show it, plays it to test it,
  and fixes what fails. When it works it tells you how to use it and leaves the sandbox open so you can try it
  yourself; only when you say so does it bring the system into the scene you were working in. Unity asks you to save
  your scene before the sandbox opens, and the agent takes you back to it afterwards.
- Agent: **subagents.** For bigger jobs the agent hands work to helpers that run on a smaller, cheaper model and
  report back: an **Explorer** that reads through your project to answer a question, a **Reviewer** that checks code
  the agent just wrote, and a **Tester** that writes a play test for a system, runs it and fixes what fails. Several
  Explorers can work at once. Each shows in the chat as one row with what it is doing — click it to watch its steps
  live, and to read its report when it has finished. Anything a helper wants to change still asks you first, the same
  as the agent itself, and says which helper is asking.
- Agent: it can now **play a scene to test it** — a few seconds of Play mode, with what was logged, any errors and
  pictures of the Game view along the way. Your Enter Play Mode settings are left as they were.

## [0.7.8] - 2026-11-29

### Changed
- **Text size for the whole plugin.** A− and A+ moved from the agent's chat to the window's header, and now resize
  every page: the Studio, My Generations, Pipelines, the agent's chat, its History and Memory, and the Preferences
  page. The standard size is Unity's own, and Unity's UI Scaling preference still scales it as it does the editor.
  ⌘− / ⌘= (Ctrl on Windows) work anywhere in a Zetta window, and ⌘0 goes back to Unity's size. A size you chose in
  0.7.7 carries over.

## [0.7.7] - 2026-11-26

### Added
- Agent chat: **Copy** under every message — yours and the agent's. Hover a message to see it; a reply copies as
  written, code blocks and lists included. Your own messages can now be selected too.
- Agent chat: **text size**. **A−** and **A+** in the chat's toolbar make the conversation and the message box smaller
  or larger, and the size is kept for next time. Shortcuts: ⌘− / ⌘= (Ctrl on Windows), and ⌘0 for the standard size.

## [0.7.6] - 2026-11-10

### Changed
- Your own API key: the model menu now lists **every model your key can use**, straight from the provider — new
  models show up as soon as the provider releases them, with no plugin or server update. It's fetched when Unity
  starts and each time you check a key in Preferences. For Z.ai (GLM), which publishes no model list, the menu keeps
  the models we've set up.

## [0.7.5] - 2026-11-01

### Added
- Pipelines: **describe the recipe and it is built for you**, as on the web. Write what the pipeline should do in the
  box over the canvas — *"a game-ready character from a photo, rigged for Unity"* — and the steps appear on the canvas,
  wired and set up. With a recipe already there, it changes it instead: *"add AI texturing at the end"* adds one step
  and keeps the rest. Either way it is one change: **Undo** brings back what was there, and it saves as you go.

### Fixed
- The Zetta 3D tab could keep Unity's cube icon after the plugin was installed or updated from Git, until Unity was
  restarted. It now shows the Zetta icon as soon as Unity has imported it.

## [0.7.4] - 2026-10-30

### Changed
- Updates: the plugin checks for a newer release every time Unity starts, so a new version shows the next time you
  open it — not up to a day later. While Unity stays open it checks again every 6 hours.
- The Zetta 3D window's tab shows the Zetta mark instead of a cube. While a newer version is out it carries an upload
  badge — blue, or red when the update is required — and hovering the tab says which version.
- Updates: the update line under the header can no longer be closed. It shows on every page while a newer version is
  out, and goes away once you update.

## [0.7.3] - 2026-10-30

### Added
- Agent: **GLM** (Z.ai) joins the providers you can run the agent on with your own API key: GLM-5.3, GLM-5.3 Flash
  and FlashX (which see pictures), GLM-5.2 and older GLM models. Use a Standard API Key from Z.ai; a GLM Coding Plan
  key doesn't work here.
- Agent: **Meta** joins them too: Muse Wonder (in preview) and Muse Spark 1.3, 1.2 and 1.1, which all see pictures and
  read PDFs. Use an API key from Meta's Model API.

- Agent: **pictures, the whole Image Studio.** Besides drawing from a description, the agent now draws in the look
  of 1–3 reference pictures, edits a picture by instructions, combines 2–14 pictures into one, and finds pictures
  you made before. Pictures come from the project (tag them with @, or **+ › Picture from the project…**), from what
  you attach to a message (files, Scene and Game captures), or from your 2D library. Results land in the library and
  show in the chat; the agent saves them as textures or sprites, or over the original file when you ask (import
  settings kept, undoable). Editing and combining are on paid plans.

### Changed
- Agent: **Scene**, **Game** and **File** under the message box are now one **+** button. It opens a menu with
  Picture of the Scene view, Picture of the Game view and File…; the pictures are greyed out on a model that can't
  see.
- Preferences › Zetta 3D: what the agent runs on is now two cards to click, **Zetta account** and **Your own API
  key**, instead of a drop-down. The own-key card names every provider and ticks the ones with a saved key.

## [0.7.2] - 2026-10-29

### Added
- **Update notifications.** The plugin checks once a day for a newer release. When one is out, a line under the
  window's header says so, with **What's new**, **Update** and **✕**. **Update** installs it through the Package
  Manager, and a URL pinned to a release tag has its tag moved. **✕** hides the line until the next release.
- An update can be marked as required, when an older version no longer works with Zetta 3D. Its line is red, and **✕**
  only hides it until Unity restarts.
- **Window › Zetta 3D › Check for Updates…**, and a **Version** section in Preferences › Zetta 3D with
  **Check for updates**.

## [0.7.1] - 2026-10-29

### Changed
- Pipelines: the canvas moves like the web's. Drag the empty canvas, or scroll with two fingers on a trackpad, to move
  around; a pinch, the mouse wheel or Cmd/Ctrl + scroll zooms (0.2× to 1.75×), and **+ − ⤢** at the bottom left zoom
  and fit every step in view. Shift-drag selects several steps; a click on the empty canvas clears the selection.
- Pipelines: a short **Controls** guide at the bottom left of the canvas — close it with ✕; **?** under the zoom
  buttons brings it back.

- My Generations: a pipeline run is one tile in the grid, as on the web — its cover with two cards fanned behind, the
  model count, "Still making" while it runs, and the Pipeline tag, in a tile's own place in the grid. Its ⋯ menu has
  Import all, Open run and Delete all. It opens in a pop-up with each model on its usual tile, step by step, and
  Import all, Delete all and Open run. While selecting, it takes all of the run's models.

- Pipelines: each run in the Runs list has a ⋯ menu with **Delete run** (**Discard run** for one that never started)
  — asked first, and not offered while the run is still going. The **Delete run** under an open run stays.

### Fixed
- Choosing pictures or models: a picked tile now shows **Selected** at once, even while the pointer is still over it.

## [0.7.0] - 2026-10-29

### Added
- Agent: **undo what it changed.** When a message is done, a card under the reply lists every script and asset it
  created, edited, moved or deleted, the folders it made, and its changes to the scene — with **Keep** and **Undo**
  on each line, and **Keep all** / **Undo all** for the rest. Changes are kept unless you undo them, and a kept change
  can still be undone. Click a line to preview it: the file's changes line by line, a new file's contents, or the
  agent's steps in the scene. Files are copied just before the agent first changes them (with their .meta, so a restored asset
  keeps its references), into `Library/Zetta3D/AgentChanges`. Scene changes are only undone while they are the
  newest in Unity's undo history, so nothing you did afterwards is taken back with them.
- Pipelines: **multi-view.** A **Multi-view seed** starts a run from pictures of each side (front required; back,
  left and right as you have them), and **Multi-view - Generate 3D** and **Multi-view - Smart 3D** make the model
  from them (or from Draw views). Run on… takes a set of pictures per run. **Multi-view - AI texturing** textures a
  model from pictures of each side: wired into its Views input from a Multi-view seed or Draw views (the same
  pictures the model was made from), or given on each run. A pipeline saved with Draw views wired into Generate 3D
  opens with its multi-view step in place.
- Pipelines: connections can be selected and removed (✕ or Delete), and either end dragged to another socket to move
  it — or onto empty canvas to remove it. A connection that can't be made says why.

### Changed
- **One Zetta 3D window.** 3D Studio, My Generations, Pipelines and the Agent are tabs in its header instead of
  separate windows; each tab keeps its place while you switch. The Window › Zetta 3D items open it on that tab, and
  a layout saved with the old windows opens the new one in their place. While the agent works, dots beside the
  **Agent** tab show it from any other tab — amber and still when it is waiting for you.
- Pipelines: Generate 3D and Smart 3D take one picture; pictures of each side go to their Multi-view steps, and wiring
  them the wrong way names the right step.

### Removed
- The **Convert** tab in 3D Studio, and Send to › Convert in My Generations.

### Fixed
- Signing in updates every open Zetta tab straight away. A window whose tab was hidden behind another stopped
  listening for sign-in changes and showed "signed out" until it was reopened.

## [0.6.0] - 2026-10-27

### Added
- Agent: **run it on your own API key** — Gemini, OpenAI, DeepSeek or Claude. In Preferences › Zetta 3D, choose
  "My own API keys" and paste a key for any provider (Check key tells you it works). Keys are kept in your system's
  key store (macOS Keychain, Windows Credential Manager, or the Linux keyring), never in Unity's preferences. The
  chat box then shows a provider menu (Zetta Account, then only providers with a key), that provider's models and
  the thinking levels each model has. Your pick runs every message; Auto thinking still adapts. Usage is billed by
  the provider, not in Zetta credits; making 3D models and pictures still uses Zetta credits. Protocol v1.7.
- Agent: images and PDFs are blocked before sending when the chosen model can't read them, and Scene / Game are
  off for models that can't see pictures. Key problems (invalid key, no credit, model unavailable) show in the chat
  with **Open settings**.

### Fixed
- The Agent window asks the server for its model list again after you sign in, or when you come back to it, so
  the menus appear without reopening the window.

## [0.5.0] - 2026-10-27

### Added
- Agent: a **thinking level menu** beside the model menu, always shown, each with its own Auto — pick the model and
  let Auto choose the thinking, or the other way round. Protocol v1.6.
- Agent: the working indicator shows the model and thinking level each turn runs on (e.g. *Capable · Low thinking*),
  and the tooltip says whether Auto or you picked them. On Auto it can step up mid-task on long or failing jobs.

### Changed
- The thinking level defaults to Auto.
- The "⇧↵ new line" hint hides in narrow windows so the Send button stays on the same line as the menus.
- Requests tell the server which plugin and Unity version you use.

## [0.4.0] - 2026-10-25

### Added
- Agent: **asks you mid-task** (`ask_user`). When it needs something to carry on, it shows a card in the chat: a
  slot to drop a prefab or object into (or pick it, or use the selection; several at once where it asks for
  several), options to choose from with "Something else…" for your own words, or a text box. Press OK and it
  continues the same turn; Skip lets it go on with its best guess. Protocol v1.5.
- Agent: @-mentions (Scene or Project picker with search), drag-and-drop tagging from the Project window and Hierarchy;
  tags show as chips and are sent as addresses, not contents (the agent opens the file itself when it works on it),
  **Add to Zetta Agent** in the Project and Hierarchy right-click menus and **⇧⌘M / Ctrl+Shift+M** tag everything
  selected at once (opening the Agent window if needed),
  any-file attachments (pictures, PDFs, inlined text/code, other files copied into the project), Game view capture.
- Agent: History panel (search, grouped by day, delete), two-level Autonomy (Ask first / Full autonomy), live
  thinking indicator, Shift+Enter for new lines, redesigned message box.
- My Generations shows "In project" for imported models, with one Import button (Place in scene is a setting) and
  download progress.

### Changed
- "Studio" is now "3D Studio"; header links to 3D Studio, My Generations, Pipelines and Agent.
- Model downloads come in 8 MB ranges with retries; toolbars no longer squeeze on short windows; pill shapes fixed.

## [0.3.0] - 2026-10-19

### Added
- 3D Pipelines window: node-canvas editor (all Studio steps, Isolate parts branching, prices, problems, undo/redo,
  autosave), batch runs on up to 20 seeds (Manual/Auto), runs view with step results, isolate-parts review, retry,
  and import of finished models.
- Library: pipeline runs grouped by run with a "Pipeline" tag; Fork a generation back into Generate / Smart 3D.
- Agent: pipeline tools (build, edit, run, status, manage, import results) and `pipeline_run_finished` events.

### Changed
- Uploads go through the API's upload relay (large files in 8 MB pieces, automatic retries, clear errors) with progress.
- Polygon counts keep what you typed when switching triangles/quads, with an inline range message.

## [0.2.0] - 2026-10-14

### Added
- Smart UV tab.
- AI edit on input pictures; library bulk delete.
- Agent: `process_model` tool; Stop in every state (and Escape).

### Changed
- Texture fit defaults to "Fit texture to mesh"; Output defaults to Geometry on unpaid plans.
- Vendor names are removed from downloaded model files.
- Gaussian splats are not supported in Unity; splat rows in the library link to zetta3d.ai.
- Splat files and UV layout pictures are no longer mistaken for meshes.

## [0.1.0] - 2026-09-28

### Added
- Browser sign-in (plugin session over 127.0.0.1) with a first-run sign-in panel.
- Studio window: Generate 3D, Smart 3D, Retopology, Segment, Texture, Auto Rig, Convert, Image Studio, Library.
- Import of finished generations (GLB via glTFast, FBX) with optional placement in the open scene.
- Zetta Unity Agent: streaming chat, Editor tools (scene, components, scripts, prefabs, materials, capture),
  compile-and-fix loop across domain reloads, approvals, per-project memory and project brief, auto routing.
