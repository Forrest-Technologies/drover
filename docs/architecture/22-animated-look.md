# Animated look: art direction and pipeline

A bot's animated look is a cut-out head that moves. This note holds the choices that make it read well at 24 to 96 px, and the pipeline that makes it. It replaces the first design, which asked an image model for every frame. Frames from a model never matched each other, cost 40 or more image calls, and could not be trusted to keep a transparent background.

## Pipeline

1. **A picture.** An uploaded picture, or one of the options the Look section generates from a description (`/look/generate`). A generated headshot is asked for as a centered head and shoulders portrait on a plain flat background, so the next step has something to cut.
2. **A cut-out.** The server removes the background once, from the picture (`PictureCutout`). A picture that already has transparency is kept as it is. Otherwise the border is sampled all the way round and cut into runs wherever its colour jumps. The longest run is the background, and any other run that matches the model fitted to it joins it, so shoulders that run off the picture are a run of their own and are kept. The background is grown inward from the edges by colour distance, never by matching one colour across the picture, so a white shirt on a white wall keeps its shirt. Where the subject runs into the edge of the picture (shoulders at the bottom), that side is feathered over about 7 percent of the picture, so the cut has no hard line. The matte edge is softened over about two pixels and the colour of the old background is taken out of the edge pixels, so the head does not carry a halo on a dark theme or a light one. A picture whose border is not one background is kept whole and the preview says `This picture has a background.`
3. **A sheet.** The server moves the one cut-out through a set of poses (`LookPuppet`) and writes every frame into one PNG with alpha (`SheetComposer`). Nothing here calls a model, so it is fast, free, the same every time, and works on a server with no image model and where `AllowImageGeneration` is off.
4. **A preview.** Every state is shown and checked before anything is kept. The server draws one state at a time (`GenerateState`, an instant call that makes no model call and gives the same frames every time, so asking again changes nothing). The preview frames are drawn at a preview edge of 128 px so the payload stays small; `Use this animation` composes the sheet again at the largest edge that fits and keeps it, `Discard` keeps nothing. There is no `Make again`: drawing is deterministic, so a second try would show the same frames. A person who wants a different look chooses another picture.
5. **Drawing.** `Avatar` plays the state the conversation is in. It draws the sheet with no plate and no circle behind it, so the cut-out stands on the surface it is on. The frame is chosen from the real time elapsed since the state began, so a slow redraw skips frames instead of slowing the loop, and the player restarts only when the state or the sheet really changes. The `Shape` property chooses `Square` (the default: the cut-out on whatever is behind it, clipped to the square of its frame) or `Circle` (the cut-out on a plate in a circle, for the small floating head). A picture and the seeded character keep their own shapes. The clip is a rectangle with a corner radius, so a circle is as round as the frame is small.

   **While the sheet is read.** The sheet is a large picture (2560 by 1536 px for the fixture) read and decoded after the screen appears, so for a moment a bot with an animated look has no frame to draw. The head then draws nothing new. It must not show the bot's picture in its ring in the meantime: that picture is the head with its backdrop, and a head that showed it and then changed to the cut-out is a visible flash from one picture to another, worst at 24 to 48 px where the ring and the grey backdrop are most of what is seen. A head that was already drawn from an earlier sheet keeps its last frame, still. The picture and the character are the fallback only for a bot with no sheet, or a sheet that could not be read. A screen that sets both gives the sheet before the picture, so the picture is not asked for in the moment before the sheet is known. The player restarts a loop only when the state, the size, the motion setting or the frames of the sheet change, so a screen redrawn around the head (a new reply streaming in, a bot list read again) does not hold the head on its first frame.

   **Which part of the sheet shows.** The whole sheet is one picture laid out on a canvas at the frame's edge times its columns and rows, and the canvas moves it up and to the left to bring one frame into the frame's square (`SpriteSheetPlayer.SheetOrigin`). It is not moved with a transform on a picture larger than its slot: on the browser build the layout cut that picture to its slot before the transform, so every frame but the first (which is at the origin) drew blank and a moving head blinked out between its frames. The browser scenes caught this by filming the header head and requiring every picture to be the cut-out.

An uploaded sheet and description still work. They are checked by the same rules.

## Frames, framing and timing

The head fills about 84 percent of the frame's height, its neck pivot is at 50 percent across and 92 percent down, and the rest is room to move, so no pose is cut off at the frame edge. Every pose is a translation, a rotation about the pivot and a squash about the pivot (a taller head is narrower, so its volume holds). Every closed loop starts and ends on the neutral pose, so the seam shows nothing. Motion is eased with a cosine, never linear. Poses are drawn from the source at twice the size and reduced, so edges stay clean.

| State | Frames | Frame ms | Loop | What moves |
| --- | --- | --- | --- | --- |
| Rest | 1 | 1000 | held | Nothing. A resting bot does not move. |
| Thinking | 10 | 130 | loops | A slow sway, the head turned a little up and to one side, one slow breath. |
| Writing | 8 | 110 | loops | A small lean down, two quiet dips for each loop. |
| Tool | 8 | 90 | loops | Quick, small side to side with a steady lean, the look of work. |
| Waiting | 10 | 200 | loops | A patient tilt left then right, one slow breath. |
| Idle | 8 | 160 | once, holds the last frame | The head settles and sinks a little, as if tired. |
| Failed | 8 | 140 | loops | The head dropped to one side, a pale red cast, a very slow breath. |
| Talking | 8 | 90 | loops | A squash and a small bob in an uneven rhythm, so it does not look like a metronome. |
| Yes | 8 | 80 | once | Two nods. |
| No | 8 | 80 | once | A shake, two swings and back. |
| Excited | 8 | 70 | once | Two bounces with a squash on landing and a little growth at the top. |
| Curious | 8 | 110 | once | A tilt in, held, then back. |
| Sorry | 8 | 110 | once | A droop and a small shrink, paler, held, then back. |

An expression plays one full pass from its own frames (a sheet that leaves one out falls back to Writing, or Rest) and then holds its last frame. Nothing in the client triggers an expression yet, so a bot shows run states only; the sheet and the player are ready for it, and returning the head to its run state when one ends is the work that goes with the first caller. Reduced motion shows the first frame of the state and its name in words, as for every state. Below 24 px one still frame shows, the neutral pose of the state.

The poses of the five expressions and of Talking are small and read as gesture rather than as a changed face. This is a choice: a cut-out head cannot change its mouth without a model, and a model cannot keep a face the same across frames. A bot with an uploaded sheet made elsewhere can have real expressions.

## Sheet layout and size

States are laid in the order `BotLookStates.All`, each state's frames side by side, row after row, ten frames to a row. `FrameWidth` and `FrameHeight` are one edge. The server picks the largest edge from 256, 192, 160 and 128 that is within `MaxLookFrameEdgePixels` and gives a PNG within `MaxFileBytes`. A frame whose pixels are the same as an earlier frame of any state is written once and described again wherever it is used, so a still state costs one frame and the neutral pose is shared by every state that starts and ends on it. The same bound holds when a sheet is saved and when a state is drawn: the server checks the frame count per state and the edge against the deployment and the space rules (hosted 12 frames and 256 px, self-hosted 24 and 512).

## Colour and themes

The cut-out has alpha and no plate, so dark and light work with no change. The `Failed` cast is made of the picture's own pixels (a fixed 14 percent mix toward the theme-independent failure red `#C4524A`), not a token, because it is baked into the sheet. A frame holds no text.

## Where it is driven

| State | When |
| --- | --- |
| Rest | Nothing is happening. |
| Thinking, Writing, Tool | The run is thinking, writing, or running a tool. |
| Waiting | A tool call waits for approval, a takeover, or a question waits for the person. |
| Idle | 10 minutes after the bot's last run ended, or after the conversation was opened with no run in the last 10 minutes. A display choice in the client. |
| Failed | The last reply failed and is still the last word, until 10 minutes after that run ended, and then Idle. |

Between a run and Idle the head is at Rest. `BotLookDriver` decides this from the facts of the conversation and a `TimeProvider`, so it is checked without a clock or a window. The conversation workspace, a chat entry, the timeline lanes and the crew rows use it. The conversation workspace starts a timer for the moment Idle is due. A chat entry, a timeline lane and a crew row have only the facts they were drawn with, so they change to Idle at their next redraw, not on a timer. A failure whose end is not known stays Failed.

## Seeing it

A look is judged by eye as well as by tests, so CI makes a finished one and shows it. The fixture is a drawn portrait
(`PortraitHead` and its parts in `tests/Drover.Engine.Tests/Bots`: shaded skin, ears, neck and collar, hair with strands and
a sheen, eyes with irises and catchlights, brows, nose, lips, on a backdrop with grain), encoded as a JPEG at quality 78 and
decoded again, so the pipeline reads real compression noise. It is a test tool and is never shipped. It goes through
`PictureCutout`, `LookPuppet` and `SheetComposer` at the largest edge the default self-hosted rules allow (256 px, the
largest edge the composer offers that fits the file bound). The drawing is seeded, so the same bytes come out every time.

`AnimatedLookFixtureTests` has a test that does nothing unless `DROVER_LOOK_FIXTURE_OUT` names a folder. With it set the
folder receives `headshot.jpg`, `cutout.png`, `sheet.png`, `sheet.json` (the body the API returns, camelCase) and `strip.png`
(the contact strip of every state). Another test, always on, checks that the portrait is drawn the same every time and that
the cut-out keeps the head and drops the backdrop.

The browser check shows that fixture in the four look scenes of `scripts/check-native-browser.mjs --look-only` (see
"Animated looks" in `18-native-client.md` for the scenes and what each measures). The `browser` job in
`.github/workflows/native.yml` makes the fixture with the fixture test, runs the look scenes as a step of their own, and
uploads the `look-screenshots` artifact: the scene pictures, a contact strip of every frame the check filmed, the measurements and the fixture's
own files. The fixture step needs the Engine test project, so it builds that project and starts its Postgres container,
which the whole project shares as an assembly fixture; that is the cost of running the real pipeline.

One limit of the cut-out shows in these pictures. `PictureCutout` grows the backdrop from the border by colour distance, so
a backdrop with a strong vignette (a light centre falling to a dark edge) or soft glows inside the frame leaves a ragged halo
or patches of backdrop around the head. The fixture's backdrop is a mild fade for that reason; a photograph with a strong
vignette would show the halo, and the preview's `This picture has a background.` note is the person's cue to try another
picture.
