<p align="center">
  <img src="docs/drover.svg" width="72" height="72" alt="The DroverHand mark: a cut-corner bot head with a lit visor" />
</p>

<h1 align="center">DroverHand</h1>

<p align="center"><strong>A crew of AI bots you run on your own server.</strong></p>

<p align="center">
  <a href="https://github.com/Forrest-Technologies/droverhand/actions/workflows/ci.yml"><img src="https://github.com/Forrest-Technologies/droverhand/actions/workflows/ci.yml/badge.svg?branch=main" alt="CI status on main" /></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-Apache%202.0-blue" alt="License: Apache 2.0" /></a>
  <a href="https://github.com/Forrest-Technologies/droverhand/releases"><img src="https://img.shields.io/github/v/release/Forrest-Technologies/droverhand?include_prereleases&label=android%20preview" alt="Latest Android preview release" /></a>
</p>

> [!NOTE]
DroverHand was formerly called Drover. Existing installations keep their database, configuration, keys, and app identifiers when upgrading.

> DroverHand is early and a work in progress. Screens change from week to week, some features are half built, and you will find bugs. Issues, fixes, and pull requests are welcome. See [Contributing](#contributing).

<p align="center">
  <a href="#quick-start">Quick start</a> ·
  <a href="#features">Features</a> ·
  <a href="#security">Security</a> ·
  <a href="#architecture">Architecture</a> ·
  <a href="#roadmap">Roadmap</a> ·
  <a href="docs/self-hosting.md">Self-hosting guide</a>
</p>

DroverHand runs AI bots on a machine you control. You give each bot a model, instructions, the tools it may use, and a place under another bot. You talk to them from a browser or an Android phone. They can call MCP tool servers, read the web, keep notes about you, run on a schedule, and pass work to the bots below them. If you add a sandbox provider key, a bot also gets a machine of its own to run commands on.

The server holds the permissions. A bot can only call a tool you granted it, and DroverHand checks the grant again each time the bot calls it.

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: light)" srcset="docs/images/readme/conversation-light.png" />
    <img src="docs/images/readme/conversation-dark.png" width="900" alt="DroverHand in a browser with a sample conversation. The status bar below the message field shows the current model and the latest reply's input and output tokens." />
  </picture>
</p>

## The idea

We wanted an assistant we could change. Hosted assistants decide which tools you can connect, how long they keep your data, and what a bot is allowed to do. With DroverHand you decide those things, and the code is Apache 2.0, so you can read it and change it.

We keep the defaults strict around other people's data and your keys. Network access starts open so a model on your own network works on day one, and one setting closes it. We add new tools and protocols as they prove useful, each behind an interface DroverHand owns, so swapping a provider means changing one project.

## Features

This is what the trunk does today. Planned work is in the [roadmap](#roadmap).

### Bots

Bots sit in a tree. The crew list on the left is how you move around: pick a bot and you land in its main conversation. A bot can hand a task to a bot below it and wait for the answer, and you can open that handoff and read it. A conversation a bot works in for another bot refuses writes from people: posting, editing, regenerating, showing a version and retrying are refused there.

If you grant the crew tools, a bot can list, create, change, and remove the bots under it. Creating a bot always asks a person first. Each run has a token cap and, on the hosted preset, a cap of 50 model calls. A run with no model-call limit still stops after 200 calls that reported no token use, so a server that reports none cannot keep a run going for ever; on your own server you can raise or remove that bound. A chain of handoffs stops at 5 levels or its cost budget; the hosted preset also caps a tree at 50 runs. On your own server, each limit is a default you can raise, including model calls and runs in a delegation tree. When a run stops at a limit or a handoff hits its cap, the card in the conversation names the limit with what was used against the cap and links editors straight to that bot's Limits settings.

Each bot gets a character drawn from a set of parts (head, visor, top, mark, tilt, and color). The visor lights up while the bot thinks, writes, or runs a tool. The same state shows in words for screen readers and for anyone who turns motion off.

### Conversations

Replies stream in, and each tool call shows its arguments, output, and result as it happens. Approving a request leaves the conversation where you were reading and puts the focus on the card that answered, so the other requests stay in view. You can edit an earlier message, regenerate a reply, open a side chat next to the main one, and read a running summary. One bot turn now reads as one unit with a compact ledger of its work. Each piece of work is one row that opens to the call when a person wants the detail. A theme sets the colors, type, density, shape and motion they are drawn in, including the corners, the yard, the live states and the characters. The default, Front Office, is neutral and round, with both sides of a conversation in bubbles; Night Yard, the first look, is still one choice away. Each comes in dark, light and black, and a person can turn their own accent color. A signed-in person's theme, mode and accent follow their account across devices; offline choices stay on the device and sync after the server is reachable. Every theme is checked when the app builds for contrast, hues, bounds, touch targets and ink. Code, tables, differences, logs and bytes in a message are drawn from what they hold. Lines can wrap, and a block can open full screen. Past 400 lines or 64 KiB a block shows the start until you ask for the rest.

Search covers your conversations, and you can save one as Markdown or JSON. Attach files and pictures; DroverHand reads PDF and office documents as text for the model. Large pictures get a static preview of at most 480 pixels on the long edge, and Download still gives the original. You can paste a picture or drop files anywhere on a conversation; a refusal says why in one sentence. The first 100 files are taken, and a pasted picture is bounded to 64 MiB and 32 million pixels. Projects group conversations around shared files. If you set up a second domain for previews, HTML a bot writes opens there, away from your session cookies.

If a conversation could not be read, the failure says so and offers Try again. Its message field stays visible but disabled, and assistive technology hears that it will be available once the conversation has loaded. The description leaves when a retry succeeds. If a model returns a completed reply containing raw tool-call protocol markup instead of a structured tool call, whether the envelope is whole or cut off before its closing tags, DroverHand shows it as an unusable tool request in the message list and in a handoff card's answer without running any command. The original response stays behind a closed disclosure for inspection, copy, export, and activity, and Try again is offered where the reply can be written again.

### Tools

You can add any MCP server with no auth, a header (stored encrypted), or a sign-in. If a server changes a tool's definition, DroverHand marks that tool's grants for review.

Built in: current time, reading a web page, web search through a search service you point it at, memory notes, image creation through the bot's model, handoffs, and the crew tools.

Sandboxes are optional and need a service key in `.env`. With one line set and a restart, the status page shows Sandboxes as configured; with no key it names the setting. With one, a bot can run commands, read and write files, and send a file back to you. A sandbox with a screen lets the bot look, click, type, and scroll, and hand the screen to you when a person has to act, for a sign-in for example. On the sandbox screen a finger or a mouse can press, move and release a pointer, drag a window, right-click with a long press, and scroll with two fingers. Held buttons are let go after 10 seconds idle or 60 seconds in all, more than eight waiting touches are turned away, and input is bounded per person and space. Each bot has a sandbox page where you can watch the screen, open a terminal, and pause, resume, rebuild, or turn it off. Uploads go to a writable directory in the image; if the destination cannot be written, the upload answers 503 with `storage_unavailable` and asks you to contact the server administrator. Check that `Files__Path` points at the persistent upload volume when you upgrade.

### Models and cost

Use the built-in hosted provider, or any server that speaks the chat completions API, including one on your own network. You can pick a named provider, paste a key, or sign in where the provider offers it. You can set fallback models for a whole space or for one bot. The Usage screen shows cost per run and per bot.

### Memory, routines, rules, and extensions

- **Memory.** A bot keeps notes per person. You can read, edit, forget, and restore them from the conversation. Self-hosted operators can [connect Honcho](docs/self-hosting.md#memory-service) so a bot can learn from private conversations and recall facts in later chats.
- **Routines.** A prompt plus a cron schedule and a time zone. Each run starts a new conversation or continues the last one.
- **Rules.** Per-bot rules that redact text, ask first, block a call, or stop the run. Starters cover "ask before anything that writes", card numbers and keys, and quiet hours. A message you write in passing that states a standing rule is offered back to you as a rule to keep, with one press to add it. Removing a rule offers Undo, even after you leave the bot editor.
- **Extensions.** One JSON file of data that adds to what a space can use: a tool server to connect, themes its members can choose, rules to add to a bot, and its own settings. You see what's in it before anything is added. It applies nothing by itself: it can't grant a tool, give a bot a rule, or change anyone's look.
- **Bot files.** A bot is saved as a file from its own menu and imported on the Bots screen. You read every character of its instructions first, and it starts paused with only the tools any new bot has.

### Apps

The web app is the same client code as the Android app, compiled to WebAssembly and served by the server at `/`. You can install it from the browser and turn on notifications. Every work screen starts with one header that names the screen, takes you back with one labelled button, and holds its icon actions. Going back names where it goes: Back to conversations or Back to bots. A thing that is gone reads as not found, as in Bot not found or Conversation not found. Setup and empty states say the next step in plain words, as in Create your first bot, A bot needs a model and Choose a bot. Conversations, search, usage and memory name what they show, as in Search messages and Loading usage. Pressable controls take their smallest height from the pointer, so a phone gives them 44 px and a desktop 32 px, and a screen shows at most one primary action at rest. Projects and Bots draw each thing to open with a card: an icon, the name as a link, one line of facts, and a place for its state or actions. Extensions use the same card frame for their name and what they hold, with their tool server, themes, rules and worded actions beneath it. Model and tool connections use that card too: the name, one line of facts and a state badge, with their actions in a More menu. Adding a connection or importing an extension opens a sheet from the header, and replacing a key or a header opens a dialog. A project opens to read its instructions, conversations and files. A new project is made from a dialog, and its name and instructions are changed in a sheet that opens on request, so neither project screen holds an open form.

The Android preview is a signed APK on the [releases page](https://github.com/Forrest-Technologies/droverhand/releases)
for Android 7 or later. You can share text, links, pictures, and documents into DroverHand from other apps, and a share
opened on a cold start still reaches the share screen. A share is cleared when a session or a server changes.
Notifications go through a push distributor you choose. The [Android guide](docs/android-preview.md) has the setup.

On Android, expand a notification to read recent replies from a conversation. Updates to the same conversation
share one notification, and updates from several conversations appear together. Tap a notification to open that
conversation in its space. On Android 12 or later, unlock your phone to reply from the notification. A sent reply
joins the stack. If the send cannot be confirmed, the notification keeps what you typed. To show reply text on the
lock screen, turn on **Show message text on the lock screen** under **Notifications**. It starts off.

## Security

We wrote DroverHand so that a bug in feature code shouldn't leak one person's data to another, and a prompt shouldn't be able to give a bot more than you granted.

| Concern | What DroverHand does |
| --- | --- |
| Isolation between people | Each row belongs to a space or a person, and PostgreSQL row-level security enforces that. The app's database role can't bypass the policies, and a test fails CI if a table has no policy. |
| What a bot may do | DroverHand only sends a model the tools its bot is granted. A child bot can't have more than its parent. The tool gate reads the grant again when the call happens. |
| Approval | Set a grant to Ask and the run waits for a person to approve or deny the call. |
| Rules | Rules run when a message arrives, before and after a tool call, and before a reply. They match on the tool, its kind, text, built-in patterns (email addresses, card numbers, keys), time of day, or how big the run has grown. A rule can also be one sentence, read by the space's decision model, before a tool or before a reply. A sentence about tools asks a person only for the calls it applies to, or when the check is unsure or fails. The other calls run, and the row records the clear. |
| Untrusted text | DroverHand treats tool results, web pages, and tool descriptions as data. They can't change a grant. |
| Secrets | DroverHand encrypts model keys, tool headers, and sign-ins with a key ring on your server, and no endpoint returns them. It scrubs known secrets and common token shapes from tool arguments and results before storing them. |
| Server policy | The operator sets limits for private network access, sandbox network and size, schedules, file sizes, handoff budgets, and open registration. The self-hosted default is loose, for one trusted operator. A stricter preset locks the rules. A space or a bot can tighten a limit but not loosen it. |
| Audit | The audit log records changes to bots, projects, extensions, and spaces, with the person who made them, or the bot and the person it acted for. |
| Web | Content Security Policy, HSTS, no framing, antiforgery tokens, and a sign-in rate limit. |
| Containers | Read-only, all capabilities dropped, `no-new-privileges`. Compose generates the database passwords on first start. DroverHand listens on localhost until you put HTTPS in front of it. |
| Supply chain | Pull requests run CodeQL, secret scanning, dependency and license checks, and workflow and Dockerfile linters. Actions are pinned to commit SHAs, and pull request code doesn't run on self-hosted runners. |

The design notes behind this table are in [docs/architecture](docs/architecture/README.md); start with [tenancy and permissions](docs/architecture/04-tenancy-and-permissions.md) and [auth and secrets](docs/architecture/08-auth-and-secrets.md). [SECURITY.md](SECURITY.md) explains how to report a vulnerability in private.

## Screenshots

<table>
  <tr>
    <td width="50%" valign="top">
      <img src="docs/images/readme/crew-dark.png" alt="The Bots screen: Sample project bot at the top, Research and Writer beneath it, and Fact check beneath Research" />
      <p>The bot tree. A bot can manage only the bots below it.</p>
    </td>
    <td width="50%" valign="top">
      <img src="docs/images/readme/rules-dark.png" alt="The Rules section of the bot editor with starter rules, and the Memory, Routines, Sandbox, Team, and Limits sections below it" />
      <p>Rules in the bot editor, with the starter rules and the limits this bot runs under.</p>
    </td>
  </tr>
  <tr>
    <td colspan="2" valign="top">
      <picture>
        <source media="(prefers-color-scheme: light)" srcset="docs/images/readme/tool-grants-light.png" />
        <img src="docs/images/readme/tool-grants-dark.png" width="600" alt="The Tools section of the bot editor: each built-in tool with Off, Ask, and Allow, a note that making a bot always asks a person, and notes that the parent bot's setting limits this one" />
      </picture>
      <p>Tool grants. Each tool is Off, Ask, or Allow for this bot, and the editor tells you when the parent bot's setting is the limit.</p>
    </td>
  </tr>
</table>

These are from the web app built from `main`, running on a laptop with a test account.

## Quick start

You need Docker with Compose. The image builds from source on your machine; CI builds it inside a 2 GB memory limit, so a small server can handle it.

```sh
git clone https://github.com/Forrest-Technologies/droverhand.git
cd droverhand
docker compose up --build
```

The log prints a one-time setup code. Open [localhost:8080/setup](http://localhost:8080/setup), enter the code, create your account, and connect a model. Compose generates the database passwords and keeps them in Docker volumes.

**Connect a model.** Pick a named provider and paste a key, or sign in where the provider offers it, or choose Compatible endpoint and give the base address of a server that speaks the chat completions API (the key is optional there). Test connection tells you whether it worked. DroverHand stores the key encrypted and won't show it again.

**Connect a tool server.** In Tool connections (`/tools`), add the server's MCP address and choose how DroverHand identifies itself: nothing, a header, or a sign-in. Then grant its tools to a bot in the bot editor (`/bots`).

**Reach it from another device.** Point a domain at the machine, open ports 80 and 443, and start DroverHand behind the bundled HTTPS proxy:

```sh
DROVER_DOMAIN=drover.example.org docker compose -f compose.yaml -f compose.proxy.yaml up --build
```

To upgrade, check out a newer commit and run the same command; migrations run before the server starts. `docker compose down` keeps your data, and `docker compose down --volumes` deletes it.

Back up the database, key ring, files, and secrets volumes together. Without the key ring, a database backup can't decrypt your stored keys.

The [self-hosting guide](docs/self-hosting.md) covers sandboxes, web search, HTML previews, running behind your own proxy, backup and restore, and moving to another machine.

<details>
<summary>Build and test from source with the .NET 11 SDK</summary>

```sh
dotnet build Drover.slnx -warnaserror
dotnet test --solution Drover.slnx
dotnet publish src/Drover.Native -f net11.0-browserwasm -p:DroverNativeTargetFrameworks=net11.0-browserwasm -c Release -o artifacts/native
NativeClient__Path=artifacts/native/wwwroot dotnet run --project src/Drover.Server
```

The server serves the browser client from the folder in `NativeClient__Path`. Publishing it needs the `wasm-tools` workload. The other client targets are in [the native client guide](docs/architecture/18-native-client.md).

The service worker and file preview tests in `Drover.Presentation.Tests` drive a real browser. They look first at `DROVER_TEST_CHROMIUM` and `PLAYWRIGHT_CHROMIUM_EXECUTABLE` when set, then at the usual Chrome, Chromium and Edge paths for this system, then at the newest Chromium in Playwright's download folder. If none is there the failure lists everything tried and the three ways to fix it. To install the Playwright browser, run `pwsh tests/Drover.Presentation.Tests/bin/Debug/net11.0/playwright.ps1 install chromium`.

</details>

## Architecture

```mermaid
flowchart LR
    subgraph clients["Clients: one codebase"]
        web["Web app<br/>WebAssembly"]
        android["Android app"]
    end

    subgraph server["DroverHand server: .NET"]
        api["API, sign-in,<br/>live event streams"]
        engine["Engine<br/>runs, tool gate,<br/>grants, rules, handoffs"]
        agents["Bot runtime<br/>Microsoft Agent Framework"]
        workers["Run workers<br/>and scheduler"]
    end

    db[("PostgreSQL<br/>row-level security")]
    vault[("Key ring<br/>and files")]
    models["Model providers<br/>chat completions"]
    mcp["MCP tool servers"]
    sandbox["Sandbox provider<br/>optional"]
    search["Web search service<br/>optional"]

    web -->|"HTTPS: JSON and server-sent events"| api
    android -->|"HTTPS: JSON and server-sent events"| api
    api --> engine
    workers --> engine
    engine --> agents
    agents --> models
    engine --> db
    engine --> vault
    engine --> mcp
    engine --> sandbox
    engine --> search
```

DroverHand builds on Microsoft Agent Framework (the `Microsoft.Agents.AI` packages) and uses as much of it as it can instead of writing its own agent loop. Each bot runs as a framework agent. DroverHand plugs its own parts into the framework's extension points: a PostgreSQL chat history provider and session store, context providers for memory notes and project instructions, middleware that checks each tool call against the bot's grants, and the framework's approval requests for tools set to Ask. All framework code lives in one project, `Drover.Agents`, so a framework update touches one place. [The agent framework notes](docs/architecture/14-agent-framework.md) list what DroverHand uses and why.

A run is a job on the server with a stored event log. The apps send what you asked for and draw what the server reports, so a dropped connection picks up where it left off. Permissions sit outside the model: grants narrow down the bot tree and DroverHand checks them when a call happens, so a prompt injection reaches no further than the bot's grants. Isolation sits in the database, where each transaction carries its identity and a missing identity returns no rows. Model, tool, sandbox, memory, search, push, file, and secret providers each sit behind an interface with its own adapter project.

More detail: [solution layout](docs/architecture/01-solution-layout.md), [run lifecycle](docs/architecture/03-run-lifecycle.md), [MCP](docs/architecture/06-mcp.md), [sandboxes](docs/architecture/07-sandbox.md), [native client](docs/architecture/18-native-client.md), and the [decision records](docs/adr/README.md).

## Roadmap

The plan is in [docs/roadmap.md](docs/roadmap.md). Each piece of work is an issue under the [roadmap label](https://github.com/Forrest-Technologies/droverhand/issues?q=label%3Aroadmap), and the issue holds its status. [ROADMAP.md](ROADMAP.md) has the larger phases.

Cards have moved past the shared contracts: `conversation.show` validates each reply against policy ceilings, people answer with the words shown on a card, and the conversation draws the stored card ([design](docs/ux/agent-cards.md), [#880](https://github.com/Forrest-Technologies/droverhand/issues/880)). Board links must use an absolute `https` address with an ASCII authority and are normalized before storage.

A few things people ask about, none of them built yet:

- Bot looks beyond the built-in characters: a picture you upload or a generated head ([#877](https://github.com/Forrest-Technologies/droverhand/issues/877)), then animated looks made from any face, even a realistic one, with a loop for thinking, running a tool, waiting, and getting bored ([#878](https://github.com/Forrest-Technologies/droverhand/issues/878)).
- Emoji reactions in both directions, so a thumbs up or a check mark reaches the bot ([#361](https://github.com/Forrest-Technologies/droverhand/issues/361), [#730](https://github.com/Forrest-Technologies/droverhand/issues/730)).
- An output pane next to the conversation that keeps the draft or code a bot is working on in view ([#879](https://github.com/Forrest-Technologies/droverhand/issues/879)).
- A tool server's answer as an interactive card in the conversation ([#510](https://github.com/Forrest-Technologies/droverhand/issues/510)).
- Code and output that read the same everywhere they show: one block with copy, wrap, save and collapse, folding JSON, whole commands, and before and after as one difference ([design](docs/ux/pretty-display.md), [#595](https://github.com/Forrest-Technologies/droverhand/issues/595)).
- A bot can ask you a question with choices or your own words, and ask for a credential it can use but never read. ([#544](https://github.com/Forrest-Technologies/droverhand/issues/544), [#207](https://github.com/Forrest-Technologies/droverhand/issues/207), [#885](https://github.com/Forrest-Technologies/droverhand/issues/885))

## Contributing

Bug reports and fixes help the most right now. Pick an issue whose acceptance criteria you can meet and open one pull request for it. The [good first issues](docs/roadmap.md#good-first-issues) are a good place to start.

Before you write code, read:

- [AGENTS.md](AGENTS.md), the rules you can't see in the code: tenancy, permissions, secrets.
- [CODE_STYLE.md](CODE_STYLE.md), the C# style guide. The build enforces most of it.
- [DESIGN.md](DESIGN.md) for any change someone will see.

The design is in [docs/architecture](docs/architecture/README.md) and the decisions behind it in [docs/adr](docs/adr/README.md). For a security problem, use the private report described in [SECURITY.md](SECURITY.md) and not a public issue.

## License

Apache License 2.0. See [LICENSE](LICENSE) and [NOTICE](NOTICE).
