# Model picker

Issues: #1277 (the data, the stored options and the view model), #1278 (the views that draw it).

Wording follows the [copy guide](copy-guide.md).

**The screen's job:** a person chooses which model answers, and the options that model supports, from one list of every model they may use.

One picker serves two places. In the conversation footer it chooses for this conversation. In the bot editor it chooses the bot's default. Both read the same view model (`ModelPickerViewModel`, `src/Drover.Presentation/ViewModels/ModelPicker/`), which has no drawing of its own. This file is the behavior the views draw. The native views, the rail, the options panel, the phone sheet and the star icon come with #1278. Until then the footer keeps the picker it has today.

## What the picker is given

| Input | Footer | Bot editor |
| --- | --- | --- |
| Models | `GET .../threads/{threadId}/models?allConnections=true` | `GET /spaces/{spaceId}/models` |
| Connections the person cannot use yet | The same answer, `Unavailable` | The same answer, `Unavailable` |
| The current choice | The model that answers now, and the conversation's own effort and web search | The bot's model, effort and web search, as drafted |
| The bot's effort and web search | Yes, so the picker can show what following the bot means | No |
| `Use the bot's default` row | Yes | No |
| Recent models | Yes, from the device (five, unchanged) | No |
| `Add a model connection` line | Owners and admins | Owners and admins |

Every option of a model carries the efforts it takes (in the shared order of `ModelEffortLevels`), whether it has built-in web search, its connection's kind name and whether the signed-in person starred it. The server fills them from the model's catalog entry with the admin's changes applied.

## Sections, in one list

The list is one scrolling list. A section is a header followed by its rows. The order is fixed:

1. `Use the bot's default` (footer only). One row, no header.
2. `Favorites`, only when the person has starred a model they may use.
3. `Recent models`, footer only, only while nothing is searched.
4. One section for each connection the person can use, named by the connection's name, A to Z.
5. One section for each connection the person cannot use yet, A to Z, with its header and one line.
6. For an owner or admin, a last line: `Add a model connection`, which opens the model connections screen.

A model can sit in Favorites, in Recent models and in its own connection's section. Row keys keep these apart (`favorite:`, `recent:` and `model:`).

There are four kinds of line and no other: a header, a model, an unavailable connection and the add line. There is no "show more" line and no button for one. The list is read by scrolling alone.

### A model row

A model row shows its name, a small provider label, a star and a checkmark when it is the current model. The provider label is:

- the connection's name in Favorites, in Recent models and in search results;
- inside a connection's own section, the vendor of a routed id (`vendor/model` shows `vendor`), and nothing when the id has no vendor, so a section never repeats its own name on every row.

Rows of a section are ordered by name, then by id.

### An unavailable connection

The section has its header and one line. The line says why, in the sentence the server gives (`Problem`), and has one action:

| The person must | Action |
| --- | --- |
| Sign in to it | `Sign in to {connection}` |
| Anything else | `Manage model connections` |

Both open the model connections screen. The models of such a connection are not rows and the keyboard never stops on its line.

## A page of the list

The list can hold thousands of models, so the view draws a page of it. The view model keeps the whole list and a `ListWindow` says which run of it is on the page: 40 rows at first, 40 more each time the reader comes near either end, and never more than 200 at once. The page grows in both directions, so every model is reachable by scrolling, and a section far down the list is reached at once from the rail. Nothing is cut from the list. A search or a change of favorites builds the list again and opens it on the highlighted row.

## The rail

The rail lists the sections: name, kind, whether it is available and whether it is the one in view. Choosing a section puts its header on the page at once, however far down it is. The view tells the view model which row is first on screen, and that sets the section in view.

## Search

The text filters the list on every keystroke. It ignores case and accents. It is split into words, and every word must match one of: the model's name, its full id, the part of the id after the last `/`, the vendor, the connection's name, or the name of the connection's kind. Words match in any order, so `large sample` finds `Sample large model`.

While there is text, Favorites and Recent models are hidden, so no model is shown twice, and the add line is hidden. A section of an unavailable connection shows only when its name or its kind matches.

## Keyboard

One row is highlighted. The view model moves it by one model (`MoveNext`, `MovePrevious`), to the next or the previous section (`NextSection`, `PreviousSection`), to the first or the last model (`First`, `Last`), and about ten models at a time (`PageDown`, `PageUp`). The keys that call them are chosen with the views in #1278. Moves skip headers, unavailable lines and the add line. A move that reaches the edge of the page extends the page, so the highlight never stops at the edge of a page. Opening the picker puts the highlight on the current model and jumps the page to it, or on the first model when the current one is not listed.

## Options for the highlighted model

The panel shows only what the highlighted model supports.

| Option | Shown when | Choices |
| --- | --- | --- |
| Reasoning effort | The model takes an effort | `Model's default`, then only the levels the model takes, lowest first |
| Built-in web search | The model has it | `Off`, `When needed`, `Always` |

A model with neither shows no panel.

The levels are worded as follows. A level a catalog reports that is not in this table is shown as itself, in sentence case.

| Level | Words |
| --- | --- |
| `minimal` | `Minimal` |
| `low` | `Low` |
| `medium` | `Medium` |
| `high` | `High` |
| `xhigh` | `Extra high` |
| `max` | `Max` |
| none (empty) | `Model's default` |

**The checked option.** For the current model it is the current choice. For any other model it is the current effort carried over when that model takes it, else the bot's effort when it takes that, else `Model's default`. Web search follows the same rule, with `Off` as the last fallback.

## What a choice holds

A choice is the whole wanted state, never a patch: the connection, the model, the reasoning effort and the web search, sent together (`ChooseModelRequest`, `ModelPickerChoice`).

| Member | Null | Empty | Any other value |
| --- | --- | --- | --- |
| Model | The bot's own model | | A model of the connection |
| Reasoning effort | Follow the bot | The model's own default, no effort sent | One level |
| Web search | Follow the bot | | `off`, `automatic` or `on` |

Every member null resets the conversation to the bot's default. The server refuses an effort the answering model does not take with `{model} takes these reasoning efforts: low, medium, high.`, and `automatic` or `on` web search on a model without it with `{model} has no built-in web search.` (`off` is always accepted).

A value that is only what following the bot already gives is sent as null, so a conversation that follows the bot keeps following it. A choice the person makes on an option is always sent as chosen. A choice that changes nothing raises nothing. The picker for the old footer (`ComposerViewModel.ChooseModel(ModelOption)`) sends no effort and no web search, as it always did, so a change of model from it is never refused for an effort the new model lacks.

## The closing rule

A choice that leaves nothing more to choose closes the picker.

- Choosing a model with no options closes it.
- Choosing a model with options keeps it open, with that model current and highlighted, so its effort is one more step.
- Choosing an option closes it.
- Choosing `Use the bot's default` closes it.

## Favorites

The star on a row changes it at once. The view model then saves it (`PUT /spaces/{spaceId}/model-favorites`). When saving fails it puts the star back and shows `DroverHand could not save the favorite. Try again.` as an error toast.

A favorite belongs to one person in one space and follows them across devices. There is no limit on how many a person keeps. A favorite whose model a refresh of the catalog removed is kept and not shown.

## The chip

The model name in the footer is the chip. It shows `{model name} · {Level}` when an effort is in effect and the model takes it, and the model name alone otherwise. With the bot's own model and the bot's effort it shows the bot's effort.

## States

| State | Words | Action |
| --- | --- | --- |
| Loading | `Loading the models.` | None |
| Failed | `DroverHand could not load the models.` | `Try again` |
| No model at all | `No model can answer yet.` | `Manage model connections` |
| Nothing matches the text | `No model matches "{query}".` | `Clear the search` |

In the bot editor a failure to load the models is the picker's alone: the rest of the Model section keeps working.

## Every string

`Use the bot's default`, `Favorites`, `Recent models`, `Add a model connection`, `Sign in to {connection}`, `Manage model connections`, `Model's default`, `Minimal`, `Low`, `Medium`, `High`, `Extra high`, `Max`, `Off`, `When needed`, `Always`, `Loading the models.`, `DroverHand could not load the models.`, `Try again`, `No model can answer yet.`, `No model matches "{query}".`, `Clear the search`, `DroverHand could not save the favorite. Try again.`

## Settings and defaults

This spec adds no setting. Favorites are stored per person per space on the server, not on the device. Recent models stay in the device's settings and keep their limit of five. The conversation's effort and web search are stored with the conversation, and a conversation that has never chosen follows its bot.

## Accessibility

- Each model row's accessible name is its name, its provider, and `Current` and `Favorite` when they apply.
- An unavailable line's accessible name is the connection's name, the sentence and the action.
- The keyboard reaches every action. A screen reader reads the checked option of each group.

## Acceptance checks

- [ ] Every sentence in this file appears exactly as written.
- [ ] 2,000 models on five connections are all reached by scrolling, and the page never holds more than 200 rows (`ModelPickerViewModelTests`).
- [ ] The footer keeps working on the picker it has today until #1278 replaces it.
- [ ] A conversation stored before the options existed follows its bot's effort and web search.
