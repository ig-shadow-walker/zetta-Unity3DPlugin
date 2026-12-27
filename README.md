<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="Documentation~/images/banner-dark.svg">
    <img alt="Zetta 3D for Unity — 3D assets and an AI agent, inside the Unity Editor. Generate, refine and import 3D models without leaving Unity, and build your game with an agent that sees your scene." src="Documentation~/images/banner-light.svg" width="100%">
  </picture>
</p>

<p align="center">
  <a href="#install"><img alt="Unity 2022.3 LTS and Unity 6" src="https://img.shields.io/badge/Unity-2022.3%20LTS%20%C2%B7%20Unity%206-15130F?style=flat-square&logo=unity&logoColor=FAF8F4"></a>
  <a href="#install"><img alt="Install from a Git URL" src="https://img.shields.io/badge/install-Package%20Manager%20%C2%B7%20Git%20URL-15130F?style=flat-square"></a>
  <a href="#the-zetta-agent"><img alt="AI agent built in" src="https://img.shields.io/badge/AI%20agent-built%20in-1677FF?style=flat-square"></a>
  <a href="#license"><img alt="Source-available" src="https://img.shields.io/badge/license-source--available-55514A?style=flat-square"></a>
</p>

<p align="center">
  <a href="#install"><b>Install</b></a> ·
  <a href="#sign-in"><b>Sign in</b></a> ·
  <a href="#3d-studio"><b>3D Studio</b></a> ·
  <a href="#3d-pipelines"><b>Pipelines</b></a> ·
  <a href="#the-zetta-agent"><b>Agent</b></a> ·
  <a href="#settings"><b>Settings</b></a> ·
  <a href="https://zetta3d.ai"><b>zetta3d.ai</b></a>
</p>

<br>

**Zetta 3D for Unity** puts your [Zetta 3D](https://zetta3d.ai) account inside the Unity Editor. Use it to:

- **make 3D models** from text, a picture or several views, and finish them: retopology, segmentation, UVs,
  texturing and rigging;
- **bring them into your project** in one click — imported, set up and, if you like, placed in the open scene;
- **chain the tools into pipelines** that run over many pictures or models at once;
- **build your game with the Zetta Agent**, an assistant that reads your scene and scripts, writes C#, builds
  prefabs and materials, looks at the Scene view to check its work, and makes the art it needs — on your Zetta
  account, or on [your own Gemini, OpenAI, DeepSeek, Claude, GLM or Meta API key](#your-own-api-key). Ask it for a
  whole gameplay system and it [builds and tests it in a sandbox scene](#build-a-whole-system) before it touches
  yours.

Everything you make is also in your library on zetta3d.ai, and everything you made there shows up in Unity.

### Meet the Zetta Agent

The **Zetta Agent** is a game-development assistant that lives in the Unity Editor and understands Unity the way
a Unity developer does. It knows your project's setup — Unity version, render pipeline, input system, packages,
scenes, tags and layers — and reads your hierarchy, components and scripts before it touches anything.

Then it does the work with Unity's own tools: it writes and fixes C#, builds scenes, GameObjects, components,
prefabs and materials, sets any property in the Inspector, runs Editor menu items, tests in Play Mode and reads
the Console. It looks at the Scene and Game views to check what it built, and makes the 3D models and images your
game needs with Zetta 3D. For bigger jobs it [builds a whole gameplay system](#build-a-whole-system) in a sandbox
scene of its own, and hands reading, reviewing and testing to [subagents](#subagents) you can watch at work. You
stay in charge: every change can be undone, by default it asks before anything risky, and you can stop it at any
moment. [More about the agent ↓](#the-zetta-agent)

<p align="center">
  <img alt="The Zetta Agent in the middle of a task: it has inspected the player and read the shooting script, and shows a card asking which prefab the gun should fire, how fast, and anything else about the smoke trail" src="Documentation~/images/agent.png" width="460">
</p>

## Install

**You need:** Unity **2022.3 LTS** or newer (Unity 6 recommended), [Git](https://git-scm.com/downloads)
installed on your computer, and a [Zetta 3D](https://zetta3d.ai) account.

1. In Unity, open **Window › Package Manager**.
2. Click **+** (top left) › **Add package from git URL…**
3. Paste the URL and click **Add**:

   ```
   https://github.com/ig-shadow-walker/zetta-Unity3DPlugin.git
   ```

   This link always gives you the latest stable release.

Unity downloads the package with everything it needs: glTFast (GLB import), the meshopt decoder (compressed
GLBs) and Newtonsoft JSON. When it finishes, the **Zetta 3D** window opens on its own.

<details>
<summary><b>Other ways to install, update and remove</b></summary>

<br>

**Edit the manifest instead.** Add this line to `dependencies` in your project's `Packages/manifest.json`:

```json
"com.zetta3d.unity": "https://github.com/ig-shadow-walker/zetta-Unity3DPlugin.git"
```

**Pin a version.** Add a release tag to the URL, for example `…/zetta-Unity3DPlugin.git#v1.1.1`. Pinning is
better for a team, so everyone gets the same build; change the tag to move to a newer release.

**Update.** From 0.7.2, the plugin checks for a newer release every time Unity starts (and every 6 hours while it
stays open). When one is out, a line under the
Zetta 3D window's header says so, on every page, with **What's new** and **Update** (installs it through the Package
Manager), and the window's tab icon carries an upload badge. Both stay until you update. You can also check any time from **Window › Zetta 3D › Check for Updates…** or **Preferences › Zetta 3D ›
Version**. If a pinned URL has a release tag, Update moves the tag to the new release. Older versions update by
hand: add the package again from the same Git URL, or delete the `com.zetta3d.unity` entry from
`Packages/packages-lock.json`. The [changelog](CHANGELOG.md) lists what each version adds.

**Remove.** Package Manager › **Zetta 3D** › **Remove**. Models you imported stay in your project.

</details>

<details>
<summary><b>Install problems</b></summary>

<br>

- **"No 'git' executable was found"** — Git isn't installed or Unity can't see it. Install Git, then restart
  Unity *and* Unity Hub.
- **A warning that a package is experimental** — the meshopt decoder is marked experimental by Unity. It's
  expected, and safe to keep.
- **The Zetta 3D window didn't open** — open it from **Window › Zetta 3D › 3D Studio**.

</details>

## Sign in

In the **Zetta 3D** window, click **Sign in with your browser**, sign in on zetta3d.ai and click **Connect
Unity**. That's it — the Editor receives its own session and never sees your password. The session is kept on
your computer, not in the project, so it never ends up in version control.

Everything is in one **Zetta 3D** window, with a tab for each part in its header:
**3D Studio · My Generations · Pipelines · Agent**. Dock it wherever you like; the items under **Window › Zetta 3D**
open it on that tab. Each tab keeps its place while you switch — a half-written message or an open pipeline is
still there when you come back. While the agent works, dots beside the **Agent** tab show it from any other tab;
they turn amber and hold still when it's waiting for you.

The right of the header shows your plan and what is left on your account: your **credits**, for making 3D models
and pictures, and your **AI tokens**, which the agent uses. The AI tokens count down while the agent works; hover
them for the exact number. On [your own API key](#your-own-api-key) the agent uses none.

## 3D Studio

The **3D Studio** tab — every tool from the web Studio, docked in the Editor.

<p align="center">
  <img alt="3D Studio on the Generate 3D tab: a prompt for a pirate treasure chest, the engine choice and the output settings" src="Documentation~/images/studio.png" width="860">
</p>

| Tool | What it does |
|---|---|
| **Generate 3D** | Text, a picture or several views → a 3D model, on Zetta N3 (paid plans) or Zetta N2 (free), with every option the web Studio has |
| **Smart 3D** | Clean, game-ready topology from the start, on Zetta Np1 or Np1.5 |
| **Segment** | Split a model into named parts (or let Smart Segment decide them) |
| **Retopology** | Rebuild a mesh at a polygon budget, as triangles or quads |
| **Smart UV** | Lay a model's UVs out again as a clean layout, keeping its textures, rig and animation |
| **Texture** | Re-texture a model from a description or a reference picture, up to 8K |
| **Auto Rig** | Rig humanoids, animals and other creatures — Standard, Mixamo, Unity Humanoid, UE5, VRM or ActorCore bone names; GLB or FBX |
| **Image Studio** | Generate, edit and compose images, and save them as textures or sprites (10 free pictures at 1K on a free account) |

Finished models import into `Assets/Zetta3D/Models/<id>-<name>/` (you can change the folder) and, with
**Place in scene** on, land in the open scene resting on the ground.

### My Generations

The **My Generations** tab — everything you've made on Zetta 3D, on the web or in Unity.

<p align="center">
  <img alt="My Generations: a grid of twelve models, with the pirate treasure chest marked In project" src="Documentation~/images/library.png" width="860">
</p>

- **Import** a model with a progress bar, or **drag it** straight into the Scene view or the Hierarchy.
- Models already in your project are marked **In project**, with **Show** and **Place** buttons.
- **Send to a tool** (texture it, rig it…), or **Fork** a generation's settings back into Generate.
- Search, filter and bulk delete. A pipeline run shows as one tile — a small deck of its models — that opens them
  in a pop-up, in the order the run made them, with **Import all**, **Delete all** and **Open run**.

Gaussian splats and worlds made on zetta3d.ai are listed too, but Unity can't use them; they open on the web.

### Characters with garment cloth

A character dressed in zetta3d.ai's **Garment Physics** tab comes into Unity with its cloth working, moving as it
does in the web preview: each cloth garment (a cape, a skirt, a coat) runs on zetta3d.ai's own cloth, from the
**Zetta Garment Cloth** component on the character — its fabric, the points held to the body as you painted them
with the cloth brush, and the body's own shape to stay out of — so a knee lifting through a robe pushes the robe
ahead of it rather than passing through, and a hand resting on a skirt stays on top of it. Garments set to follow the body or to stay rigid need nothing extra; they
arrive rigged.

- **From My Generations**, it happens by itself: the outfit's settings are saved beside the model as
  `<name>.outfit.json`, and the cloth is set up when it is placed — now, or whenever you drag it into a scene later.
- **By hand**, put the GLB in your project with its `<name>.outfit.json` beside it. Drag the model into a scene and
  its cloth is set up. To do it on demand — or with a file from anywhere — select the model and choose
  **GameObject › Zetta 3D › Set Up Garment Cloth**.

The cloth made from the outfit is saved beside the model as `<name>.cloth.asset`; setting it up again makes it anew.
It runs in Play mode, after the character's animation each frame; in the editor the garment shows as it was made.
Turn the component off and the garment is drawn as a plain skinned mesh again. A `<name>.unity-cloth.json` on its
own (zetta3d.ai's older download for Unity) still sets up Unity's own **Cloth** component with capsule colliders.

**Skin Contact**, on the component, is how closely the cloth keeps to the body's real skin, to keep knees and elbows
from coming through it and belts on top of it:

| Skin Contact | What it does | A long robe, each frame* |
| --- | --- | --- |
| **Automatic** | Full, and Light on phones and tablets. What every character starts with. | |
| **Full** | Every point of the garment is kept out of the skin, every frame. | about 4.5 ms |
| **Light** | The same with fewer points, looked at every other frame. | about 3.7 ms |
| **Off** | Only the body's rounded shape. The fastest; skin can show where a joint bends. | under 2 ms |

\* On an Apple M4 Pro in an IL2CPP build. The Editor takes about two and a half times as long. With a crowd on screen,
use Light or Off for the ones further away; a script can change `skinContact` while the game plays.

Characters set up with an earlier version of the plugin are brought up to date when you open the project, as long as
the model and its `<name>.outfit.json` are still beside the `<name>.cloth.asset`.

## 3D Pipelines

The **Pipelines** tab — chain the Studio's tools into a reusable recipe on a node canvas: the same
pipelines as on [zetta3d.ai/pipelines](https://zetta3d.ai/pipelines).

<p align="center">
  <img alt="The Pipelines node canvas: picture seed, remove background, generate 3D, retopology, AI texturing and auto rig, with the Generate 3D step's settings open" src="Documentation~/images/pipelines.png" width="860">
</p>

- **Describe it** in the box over the canvas — *"a game-ready character from a photo, rigged for Unity"* — and the
  recipe is built on the canvas, every step wired and set up. With a recipe there, describe a change instead (*"add AI
  texturing at the end"*, *"use quads"*): what you didn't ask to change stays as it was. **Undo** brings back what was
  there.
- Start from a **picture**, a **model**, or **pictures of each side** (a Multi-view seed: front, and back, left and
  right as you have them), then add steps: Remove background, AI edit, Draw views, Isolate parts (one branch per
  part), Generate 3D or Smart 3D — from one picture, or their **Multi-view** steps from pictures of each side —
  Retopology, Segmentation, AI texturing (from a picture or a description) or **Multi-view - AI texturing** (from
  pictures of each side — wire in a Multi-view seed or Draw views, or give them on each run), Smart UV and Auto rig.
- Move around as on the web: drag the empty canvas, or scroll with two fingers on a trackpad; zoom with a pinch, the
  mouse wheel, Cmd/Ctrl + scroll or the **+ − ⤢** buttons (bottom left). **Shift**-drag selects several steps. The
  **Controls** card beside them sums this up; close it with ✕, and **?** brings it back.
- The canvas checks every step as you build, saves on its own, and has undo and redo. Click a connection to select
  it — **✕** or **Delete** removes it — and drag either end to another socket to move it, or off onto the canvas to
  remove it. A connection that can't be made says why.
- **Run** a pipeline on up to 20 pictures, models or sets of pictures at once — **Manual** (it waits for you before
  each step) or **Auto**.
- Runs keep going on the server even if Unity is closed. The **Runs** view shows every step's result, lets you
  review isolated parts and retry a failed step, and imports the finished models into your project.

## The Zetta Agent

The **Agent** tab — a game-development assistant with a full understanding of Unity, working directly
in your open project. Tell it what you want in plain words, the way you'd brief a teammate, and it plans the work,
does it in the Editor, and checks the result.

### How it works

1. **Understand.** With every message it gets a picture of your project — Unity version, target platform, render
   pipeline (Built-in, URP or HDRP), color space, input system, scripting backend, packages, open scenes, the
   hierarchy, your selection and any compile errors — and it reads further wherever the task needs it.
2. **Plan.** It works out what to change, following the conventions already in your project rather than its own.
3. **Build.** It makes the changes in the Editor with Unity's own tools, one visible step at a time in the chat.
4. **Check.** It waits for scripts to compile and fixes any errors, reads the Console, plays the scene for a few
   seconds, and looks at the Scene or Game view to see whether the result is right — then tells you what it did
   and how to try it.

### What it understands

- **Your project:** Unity version and platform, render pipeline, color space, input system (old, new or both),
  scripting backend, installed packages, build scenes, tags, layers and folder layout.
- **Your scenes:** every open scene's hierarchy, each object's components and their serialized values, and what
  you have selected.
- **Your code:** it reads and searches your scripts, knows the current compile errors, and reads the Console's
  errors, warnings and logs.
- **What things look like:** it captures the Scene or Game view — the current angle, from around an object or
  from above — and actually looks at the picture. Pictures of the Game view include your HUD when it is a Canvas
  (Screen Space - Overlay canvases are drawn in; UI Toolkit panels are not yet).
- **Your Zetta 3D library:** every model you've made, so it can reuse one before making something new.

### What it can do in Unity

| Area | What it does |
|---|---|
| **Scripts** | Writes new C# scripts and edits existing ones, waits for compilation and fixes its own errors |
| **Scenes and objects** | Creates, opens and saves scenes; creates, moves, renames, reparents, tags, activates and deletes GameObjects; creates primitives and prefab instances |
| **Components** | Adds and removes components — Unity's or your own scripts — and sets any serialized property: numbers, vectors, colors, enums, references to objects and assets |
| **Prefabs and materials** | Saves objects as prefabs, creates materials for your render pipeline and assigns them |
| **Assets** | Finds, moves and organizes assets; saves generated images as textures or sprites |
| **Testing** | Plays a scene for a few seconds and reports what was logged, every error, and pictures of the Game view along the way; enters, pauses and exits Play Mode; reads the Console |
| **Gameplay systems** | Builds a system on its own in a sandbox scene, tests it there, and brings it into your scene when you say so. See [Build a whole system](#build-a-whole-system) |
| **Bigger jobs** | Hands reading through the project, reviewing new code and test-and-fix loops to helpers that report back. See [Subagents](#subagents) |
| **The Editor itself** | Runs Editor menu items, and undoes its own steps when you ask |
| **3D models** | Generates 3D models, runs the finishing tools (retopology, Smart UV, texturing, rigging, segmentation), then imports and places the results |
| **Pictures** | Draws pictures from a description or in the look of references, edits a picture by instructions, combines several into one, and finds the ones you made before — then saves them as textures or sprites, or over the original. See [Pictures](#pictures) |
| **Pipelines** | Builds a pipeline from a description, runs it on your pictures or models, follows the runs and imports what they make |

**Every change it makes goes on the Undo stack**, named after what it did, so **Edit › Undo** takes it back.

### Things to ask it

- *"Add a third-person player controller with a follow camera."*
- *"Make the coins spin when you collect them, and add a score counter in the corner."*
- *"The enemies walk through walls — find out why and fix it."*
- *"Change the projectile the gun fires to a rocket that leaves a smoke trail."*
- *"Create a telekinesis system."* — built and tested in a sandbox scene first; see
  [Build a whole system](#build-a-whole-system).
- *"How does saving work in this project? Which scripts touch the save file?"*
- *"Generate a low-poly treasure chest and put it next to the player."*
- *"Build a pipeline that generates, retopologizes, textures and rigs a set of props, and run it on these five
  pictures."*
- *"Make @Hero.png a night-time version and replace the original."*
- *"Put the knight from this picture into the castle background, as a 16:9 title screen."*
- *"Look at my scene and tell me what's here."* — or switch to **Ask** mode to explore a project safely.

### Build a whole system

Ask for a gameplay system — *"create a telekinesis system"*, a grappling hook, an inventory, a dash, health and
damage, a day-night cycle — and the agent follows its **System Creator** playbook: it builds the system on its
own, proves that it works, and only then touches your scene.

1. **Plan.** It names the system and says in a few lines what it will do, its parts, how the player uses it and how
   it will be tested. It looks at your scene to learn what the system has to fit — your player, camera, layers and
   tags — and changes nothing there.
2. **Open a sandbox.** A new, empty scene with a camera and a light, saved in the system's own folder. Unity asks
   you to save your open scenes first.
3. **Build it to stand alone.** Scripts with a clear public API and the input kept apart from the logic, tuning
   values in the Inspector with tooltips, events other systems can hook into, and one prefab: the thing you drop
   into a scene.
4. **Set the sandbox up.** A ground, a stand-in player if the system needs one, and props to try it on.
5. **Test it.** It writes a test script that drives the system through its API, plays the scene, reads every
   check, error and picture of the Game view, and fixes what fails — until every check passes, or it tells you
   exactly what still doesn't.
6. **Tell you.** What it built, the keys or buttons, the settings worth tuning, how it was tested, and what it
   could not test without a person playing. The sandbox stays open, so you can press Play and try it yourself.
   Then it asks what next: add it to your scene, change something, or leave it in the sandbox.
7. **Bring it in — when you say so.** It takes you back to your scenes as they were, places the prefab, connects it
   to your player and camera, and plays your scene to check. The stand-in player, the test props and the test
   script stay behind.

Everything for a system lives in one folder, so it is easy to find, move or reuse in another scene:

```
Assets/Systems/Telekinesis/
├── Scripts/                    the system itself
├── Prefabs/Telekinesis.prefab  what goes into your scene
├── Materials/
├── Settings/                   tuning values, when there are many
├── Sandbox/                    the test script and the stand-ins
└── Telekinesis Sandbox.unity   the scene it was built and tested in
```

To change a system later, just ask. The agent reopens its sandbox, changes it there and runs the test again — and
because your scene uses the prefab, the change reaches it too.

A play test runs with Unity's domain reload turned off, so it starts quickly; your Enter Play Mode settings are put
back when it ends.

A test script can ask for a picture at the moment it wants one checked: logging `[ZettaTest] CAPTURE: paused` gives
the agent a picture of the Game view right then, by that name, and `[ZettaTest] CAPTURE 9x16: hud on a phone` pictures
the camera and canvases at another screen shape without changing your Game view. A play test returns up to four
pictures.

### Make a character

Ask for a character — *"make me a fantasy knight with a sword and shield"*, a creature, a robot, a mascot — and
the agent follows its **Character generation** playbook, the same one as Agent 3D on zetta3d.ai. It is built in:
nothing to install.

1. **Concept.** Two pictures: a front, side and back character design sheet, then a 3D-model render of the same
   character. If the brief is thin it asks one question first, such as the style. Ask for changes until you like it;
   when the design itself changes, the sheet is made again to match.
2. **Break it down.** When you say to build it, the agent lists the character's basic parts — the body (with its
   clothes and armour), the head, and each thing it holds — and asks you to confirm. Name more parts if you want
   them split too.
3. **A picture of each part.** Each part is redrawn whole from the render, the body in an A-pose with the legs apart
   for rigging (a T-pose if you ask). The render and the sheet are saved to `Assets/Characters/<Name>/Concept/`.
4. **A 3D model of each part.** One Generate card per part — the body as a clean, game-ready mesh, the head and the
   items in full detail — each starting when you press **Generate**. The models arrive side by side under
   `<Name> (parts)` in your scene. Then it offers to rig the body for Mecanim.

### Subagents

For bigger jobs the agent hands part of the work to **subagents**: helpers with their own conversation and tools,
which do one job and report back in a page. The agent keeps the page, not the thirty scripts that were read to
write it — so long tasks stay quick and cost less.

| Subagent | What it does | Changes the project |
|---|---|---|
| **Explorer** | Reads your scripts and scenes to answer one question — *"how is damage dealt, and where?"* Up to four work at once, each on its own part of the question. | No |
| **Reviewer** | Reads code the agent just wrote with fresh eyes, and lists what is wrong with it before you find out. | No |
| **Tester** | Writes a play test for a system, plays the scene and fixes what fails until it passes. It works alone. | Yes |

Subagents are on by default. The agent decides when one is worth it — it still does small things itself — and the
System Creator uses the Tester and the Reviewer as part of its steps.

- **Watch them work.** Each subagent is one row in the chat with what it is doing right now, such as
  *Explorer: the damage code · Reading Assets/Health.cs… · 3 steps*. Click the row to open it: its task, its
  steps as they happen, what it is saying, and its report when it has finished.
- **You stay in charge.** A subagent follows the same [Autonomy](#autonomy) setting as the agent: whatever would
  ask you first still does, and the card says which subagent is asking. **Stop** stops them too. In **Ask** mode
  only the Explorer and the Reviewer run, since they change nothing.
- **Their models are picked for the job.** The Explorer runs on **Fast**; the Reviewer and the Tester on
  **Capable** — never above your plan, or above a model you picked yourself. Each is billed at the rate of the
  model it ran on.
- **On your own API key** they run on your key as well: the Explorer on that provider's small, fast model when
  your key can use it, the others on the model you picked.
- **Turn them off** under the message box, beside the thinking level: pick **No subagents** and the agent does all
  of the work itself — the System Creator's testing and review included. It applies from your next message.

### Skills

Skills are playbooks for whole kinds of jobs: a save system, a dialogue system, a menu flow. Two come built into
the agent — **System Creator** and **Character generation** — and more are published online, each with its author,
a description and a version, so new ones arrive without a plugin update.

- **You see when one is in use.** When the agent takes up a skill, built in or added to your project, the chat shows
  it as its own row: **Using skill · Character generation**.

- **Add one to your project.** Click **Skills** in the chat box, beside **+**. The list shows every skill with its
  author and what it is for. Click **Add to project** and the skill is downloaded and installed.
- **The agent follows them.** It is told which skills the project has on every message, and reads a skill before
  the job it is for. Before a bigger job it can also search the list and add a skill itself, and tells you in a line.
- **They live in your project.** A skill is a folder under `Assets/Zetta3D/Skills/<name>/`: a `skill.json`, a
  `SKILL.md` and the plain-text files it comes with. Templates are `.txt` files, so Unity never compiles them. They
  go into version control with your game, and you can read or change them.
- **Keep them up to date.** **Update** appears on a skill when a newer version is out. **Open** shows its `SKILL.md`
  and **Remove** deletes it from the project. To keep the list open, use **Window › Zetta 3D › Agent Skills**.

### Pictures

The agent has the Image Studio's tools, and works with pictures from three places: the project (tag one with
`@`, or **+ › Picture from the project…**), the pictures you attach to a message (a file, or the Scene or Game
view), and your Zetta 2D library (the ones made here or on zetta3d.ai).

- **Draw** a picture from a description — a texture, a sprite, UI art, a concept — or **in the look of** one to
  three reference pictures.
- **Edit** one picture by instructions: *"make it night"*, *"remove the background"*, *"give him a red cape"*.
- **Combine** two to fourteen pictures into one: a character in a scene, props in a lineup, a pattern on an object.

Each result is a new picture in your 2D library, shown in the chat — your project file isn't touched until the
agent saves it, as a new texture or sprite, or **over the original** when you ask (its import settings stay, and
**Undo** in the changes list brings the old one back). A free account gets 10 pictures in all — drawn, edited or
combined — on Flash at 1K; paid plans have no limit, Pro and up to 4K.

### Memory

It keeps notes and a brief for each project — what the game is, its conventions, decisions you've made — plus
your preferences across all your projects, and uses them in every conversation. Open **Memory** to see, edit or
delete any of it. Your past conversations are in **Chats**, beside the conversation.

### Modes

Choose how the agent works in the **⋯** menu at the top of its window.

| Mode | What it does |
|---|---|
| **Agent** *(default)* | Works in the Editor: reads, then writes scripts, builds objects and makes art. |
| **Ask** | Reads your project and answers questions — explains code, finds things, suggests fixes — and **changes nothing**. |

### Autonomy

Choose how much it checks with you, under the message box.

| Autonomy | What it does |
|---|---|
| **Ask first** *(default)* | Shows a card and waits for your OK before it deletes anything, generates or processes a 3D model, or runs a pipeline. |
| **Full autonomy** | Never stops to ask. It carries the whole request through to the end on its own, and notes every step it approved for itself in the chat. |

Either way, the agent does not go round in circles on your tokens. When something it tries keeps failing — a play
test, a fix that does not compile — it stops after ten failed tries and tells you what is still wrong, what it tried
and what it would try next. A very long job also stops to check in after sixty rounds with the Editor. Reply
*carry on*, or give it a hint, and it picks up from there.

### Model and thinking

Two menus under the message box: the model and the thinking level, each with its own **Auto**. On Auto, every
message goes to the right model with the right amount of thinking — quick answers stay quick, and harder work gets
more care. When a job turns out longer than it looked, or keeps hitting errors, Auto steps up mid-task. You can also
pick **Fast**, **Capable** or **Intelligent** yourself, a thinking level from **No thinking** to **Max**, or one of
each and leave the other on Auto.

While it works, the agent shows which model and thinking level it is on (for example *Capable · Medium thinking*);
hover it to see whether Auto or you picked them. [Subagents](#subagents) get a model of their own, picked for
their job.

### Your own API key

Run the agent on your own API key, on any plan. It works today with **Gemini**, **OpenAI**, **DeepSeek**,
**Claude**, **GLM** (Z.ai) and **Meta** (Muse).

1. Open **Unity › Settings › Zetta 3D** (Windows: **Edit › Preferences › Zetta 3D**).
2. Under **Zetta Agent — what it runs on**, click **Your own API key**.
3. Paste a key next to a provider and click **Save**. It is checked straight away; **Get a key** opens the
   provider's page if you don't have one yet.

<p align="center">
  <img alt="Preferences › Zetta 3D, the Zetta Agent section set to the user's own API keys, with a saved key for each provider, each with Check key, Replace and Remove" src="Documentation~/images/own-keys-settings.png" width="640">
</p>

Under the message box, the first menu then says what the agent runs on: **Zetta Account**, or one of the
providers you saved a key for. Pick a provider, then any of its models and a thinking level — only the levels that
model has are offered, and **Auto** still decides the thinking for each message. The model you pick is used for
every message; switch back to **Zetta Account** at any time.

<p align="center">
  <img alt="The Zetta Agent on the user's own OpenAI key: the menus under the message box read OpenAI, GPT-6.1 Sol and Medium thinking, after the agent added health bars to every enemy" src="Documentation~/images/agent-own-key.png" width="640">
</p>

- **Billing.** What the agent uses on your key is billed by that provider, not in Zetta credits. Making 3D models
  and pictures still uses Zetta credits.
- **Your key stays yours.** It is kept in your system's key store — macOS Keychain, Windows Credential Manager or
  the Linux keyring — never in Unity's preferences or your project. It goes to Zetta 3D only to run your messages
  and is never saved on our servers.
- **Pictures and PDFs.** Some models can't read them: the Scene and Game pictures under **+** turn off, and the agent tells you
  before sending a file the model can't open.
- **GLM keys.** Use a **Standard API Key** from Z.ai's API Keys page. A GLM Coding Plan key doesn't work here.
- **If the key stops working** — wrong, out of credit, or the model is unavailable — the chat says so and
  **Open settings** takes you to the key.

### Point it at things

<p align="center">
  <img alt="The agent's message box with Coin.cs and HUD tagged as chips, and the @ picker open on the project's scripts" src="Documentation~/images/agent-mention.png" width="460">
</p>

- **Type `@`** to tag a scene object or a project asset: pick **Scene** or **Project**, then search.
- **Drag** assets from the Project window, or objects from the Hierarchy, onto the chat.
- **Right-click › Add to Zetta Agent** in the Project window or the Hierarchy, or select things and press
  **⇧⌘M** (**Ctrl+Shift+M** on Windows). Several selected items are all tagged at once.

A tag shows as a chip and is sent as the item's address, not its contents — the agent opens the file or inspects
the object itself when it gets to work on it.

### Your chats and your library, beside the conversation

As in Agent 3D on zetta3d.ai, the chat sits between two columns: **Chats** on the left — your conversations in
this project, newest first, with a search — and **Library** on the right, with your **3D models** and **Pictures**.
Open or close either one from the toolbar; the window remembers. In a narrow window they open over the chat instead,
and close again once you've picked something.

- **Drag** a model or a picture from the library onto the chat, and it's tagged in your message — the agent gets its
  id and can work on it straight away: edit the picture, build a 3D model from it, save it into the project, import
  the model, place it or finish it (retopology, UVs, texture, rig, parts).
- **Several at once:** click tiles to pick them, then drag any picked one — they all go — or press **Add to chat**.
  A double-click adds one.
- A model also drops straight into the **Scene view** or the **Hierarchy**, as from the 3D Studio's library — and a
  model dragged from the 3D Studio's library onto the chat is tagged too.
- Right-click a tile to **Import into the project**, **Place in the scene** or **Save into the project**.

**Attach** with **+** under the message box: **Picture of the Scene view**, **Picture of the Game view**,
**Picture from the project…** or **File…** — or drop files in. Pictures and PDFs go to the agent, code and text files are read in, and anything else
(models, audio, fonts…) is copied into `Assets/Zetta3D/Attachments/` and tagged.

### It asks when it needs you

When the agent needs something from you to carry on, it shows a card in the chat and waits:

- **a slot** to drop a prefab, asset or scene object into — or pick it, or click **Use selection**;
- **options** to choose from, with **Something else…** for your own words;
- **a text box** to describe it yourself.

Click **OK** and it continues where it left off. **Skip** lets it go on with its best guess.

### Undo what it changed

When a message is done, a card under the reply lists what it changed: each script and asset it created, edited,
moved or deleted, any folder it made, and its changes to the scene. Click a line to open its preview: what changed
in the file, line by line (or all of it, for a new file), or the agent's steps in the scene — with **Open** to see
the file in your code editor.

- **Undo** on a line puts that one back — an edited file returns to its version from before the message, a new
  one goes to the trash, a deleted one comes back, a moved one moves back.
- **Keep** on a line says you're happy with it. Leaving a line alone keeps it too — Keep just marks it on the card,
  and a kept line can still be undone later.
- **Keep all** and **Undo all** do the same for everything in the message you haven't decided on yet. Once every
  line is kept, **Undo all** still puts the whole message back.

The copies it restores from are kept in your project's `Library` folder, never in your project or version control.
The scene's changes can only be undone while they are the newest in Unity's undo history: if you've changed the
scene since, undo that first with **Edit › Undo**. Each of the agent's scene changes is also in **Edit › Undo** on
its own, named after what it did.

### Copy and text size

Hover any message — yours or the agent's — and **Copy** appears under it. A reply copies as written, code blocks
and lists included.

**A−** and **A+** in the window's header make the text smaller or larger on every page of the plugin, not only
the chat. The standard size is Unity's own. Shortcuts: **⌘−** / **⌘=** (**Ctrl** on Windows), and **⌘0** to go
back to Unity's size.

### Stop

**Stop** (or **Esc**) ends whatever it's doing, straight away — any subagents included. Nothing starts again until
you send a new message.

## Settings

**Unity › Settings › Zetta 3D** (Windows: **Edit › Preferences › Zetta 3D**): your account, what the agent runs
on and [your own API keys](#your-own-api-key), the import folders and the preferred mesh format (GLB or FBX).

Project settings live in `ProjectSettings/Zetta3DSettings.json`, including the project id the agent's memory is
tied to. **Commit that file**, so everyone on your team shares one project memory.

## License

Source-available, not open source — © 2026 Zetta 3D. The source is published so you can install and audit it; it
may not be copied, modified or redistributed. See [LICENSE.md](LICENSE.md).
