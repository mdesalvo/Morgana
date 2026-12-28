# Cauldron — Morgana's reference frontend

## What is Cauldron

A **Blazor Server** application, the reference channel for Morgana: a conversation written in an open
book on her table, with streaming, quick replies, rich cards, typing indicators and conversation
persistence across browser sessions.
REST for the conversation lifecycle, SignalR for delivery.

It occupies the **rich-Web** quadrant of the channel matrix; Grimoire holds rich-TTY, Rune holds
poor-TTY. It lives at `Channels/Cauldron/`, its own solution of four projects.

## Layout

One process and one image, in projects that reference each other one way only:
`Cauldron.Blazor` → `Cauldron.Services` → `Morgana.Contracts`.

- **`Cauldron.Blazor`** is the application: `Program.cs` with its settings, plus everything the visitor sees. `Services/` holds
  what serves the screen: chat state, streaming, conversation lifecycle, browser storage, landing message. `Components/` holds the
  Razor components, of which the `RichCard*` family is one per card `type` discriminator, dispatched by `RichCardComponent.razor`.
  `Messages/` holds the shapes that are **not** wire contracts. `wwwroot/js/` holds the three scripts: `book.js` for the book,
  `speech.js` for Morgana's voice, `animation.js` for the painted room and Morgana alive in it
- **`Cauldron.Services`** is what Cauldron does away from the screen: `MorganaClientService` for REST, `SignalRService` for the
  hub, the handler that signs both, the voice and the contract of its vendors, Markdown, the trusted image domains and the telemetry.
  **It knows nothing of the page**: what a refusal means to the visitor is decided by `ConversationLifecycleService`, which
  makes no HTTP call of its own
- **`Cauldron.TextToSpeechModels`** holds one project per vendor of the voice, today `AzureSpeech`, `Google`, `Ollama` and `OpenAI`. Each is a plugin: `Cauldron.Blazor` builds
  it into `plugins/` and loads it at startup without ever referencing it
- **`Widget`** is a static-asset RCL, described below

Each project declares its own packages, while `Directory.Build.props` holds only what all of them share.

## Wire contracts: nothing is duplicated

`Cauldron.Services` takes a `ProjectReference` on **`Morgana.Contracts`** and Cauldron consumes its types directly —
requests *and* responses, the very types `MorganaController` returns. There is no hand-written
mirror to keep in lockstep: change a contract once, in `Morgana.Contracts`.

They are immutable records, so code that once mutated one in place rebuilds with `with` expressions.

**`MorganaChatMessage` is a wire DTO, not the UI model.** `ConversationLifecycleService.MapToChatMessage`
projects it onto `Cauldron.Blazor/Messages/ChatMessage.cs`, which adds state the server knows nothing about (typing
indicator, streaming flag, selected quick reply) and has its own richer `MessageType`. **Keep the two
enums apart**: the mapping switch is exhaustive on purpose, so a value added server-side breaks the
build here instead of silently landing on the wrong styling.

Channel identity lives channel-side, in `Cauldron.Services/Messages/CauldronChannelMetadata.cs`, never on the shared
contract. The Dockerfile mirrors the repo layout under `/src` so the project reference resolves.

## Channel handshake

```csharp
Coordinates  = { ChannelName = "cauldron", DeliveryMode = "signalr" }
Capabilities = { SupportsRichCards: true, SupportsQuickReplies: true,
                 SupportsStreaming: true, SupportsMarkdown: true, SupportsForms: true, MaxMessageLength: null }
```

Because Cauldron declares everything, `AdaptingChannelService` short-circuits without calling the
LLM. Exercising the degradation path is Rune's job.

## Authentication

`MorganaAuthHandler` is a `DelegatingHandler` minting short-lived JWTs: HMAC-SHA256 with the key from
`Cauldron:Authentication:SymmetricKey`, issuer `cauldron`, audience `morgana.ai`, five minutes,
regenerated per request. Used by the named `HttpClient` through the handler pipeline and by
`SignalRService` through its `AccessTokenProvider`.

**Onboarding a fresh Morgana instance:**
1. Add `{ "Name": "cauldron", "SymmetricKey": "<≥256 bit, base64>" }` to `Morgana:Authentication:Issuers[]`.
   That list holds **channels and nothing else**: the key buys the conversation API (REST plus
   SignalR) and nothing published under `/a2a`, which only a declared partner reaches
2. Put the same key under `Cauldron:Authentication:SymmetricKey` through user-secrets or an
   environment variable, never a commit
3. Start Morgana (`:5001`), then `dotnet run` from `Channels/Cauldron/Cauldron.Blazor/` (`:5002`)

## Streaming

First chunk removes the typing indicator, creates a streaming `ChatMessage` and starts the typewriter
timer; each tick consumes N chars from the buffer. **The complete message never cuts the typewriter
short**: it usually arrives long before the text is typed, so `FinalizeStreaming` only hands over the
server-authoritative text, which may differ from what was streamed if the channel adapter rewrote the
message. The rest is typed out, within three seconds at most, then the buttons and the card appear and
the visitor's page opens. A reply that follows another waits on `RevealCompletion`.

**One repaint at a time waits its turn** (`Index.razor`): a repaint queued for every tick would hold up
each message behind it, with a timing that changes with the weight of the page.

## The wait for Morgana

Two waits, never mixed. **The glow** (`sparkle-loader.css`) is drawn by `_Host.cshtml` with its landing
line before the circuit opens. It covers the window until Morgana's first message has landed and the
paintings are loaded: then the room and the book appear at once and the welcome is typed out on the
blank page, though it arrives whole. It alone keeps the typewriter's own pace to the end. While Morgana cannot be
reached the landing line gives way to `Cauldron:UnreachableMessage` in red: it is the one failure told under the
glow. The page wakes on its own as soon as she answers. **The stars** on her page wait for an answer, turn after turn.

## Startup

Backend URL and signing key are checked before anything is registered, both problems reported at
once: the URL must be absolute `http(s)`, the key must no longer be the shipped `_SECURE_OVERRIDE_`
marker. Each is fatal and the process exits with code 1: refusing here beats failing one request at a time with visitors already on
the page. There is no callback address to check: replies come down the hub connection Cauldron opens.

## A turn that never comes back

Delivery is a push, so a reply reaches a client that is connected and in its group. Two things can
break that. Both used to leave the composer shut with the typing indicator pulsing until a
reload:

- **A reconnection.** The new connection id belongs to no group, so a reply pushed in between is
  gone. On coming back online Cauldron reads the conversation's history and delivers whatever Morgana
  replied past the latest reply it was given, **through the same handler a push takes**: a reply cut
  short mid-stream is finalised with the full text, exactly as if the push had arrived. Only
  Morgana's side is recovered: the user's own turn is already on screen.
- **A backend that accepts the turn but never answers.** A deadline of `Cauldron:ReplyTimeoutSeconds`
  measures silence: every chunk pushes it back while a typewriter still revealing text holds it off.
  When it expires the history is asked first: only a turn with nothing there is given up on,
  freeing the composer with a notice. What a stream had revealed stays as the partial reply it is.

Both paths compare **Morgana's timestamps only**. Morgana dates a reply identically on the push and
in the history while `ChatStateService.LatestDeliveredTimestamp` records the latest one on screen, so
a reply is never missed or shown twice whatever this host's clock says. The deadline fires on a
timer thread and only signals: the page settles the turn on the circuit, which alone touches what
is on screen.

A Morgana restart needs nothing from Cauldron beyond the above: the conversation is served from its
record on the next message, active agent included.

## Morgana's voice

Optional, off unless `Cauldron:TextToSpeech:Enabled`: a vendor speaks the replies while the text is written as always.
**The text never waits for the voice.**

- **One call per reply, on the final text.** `Index.razor` hands each complete message to `IVoiceService`, which keeps its spoken
  words aside under a random id and puts the id on the horn (`VoiceButton.razor`). Cards, quick replies, notices and a resumed
  history are never spoken
- **Never heard before it is read**: a reply is offered to the voice once it is on the page, being typed or whole when Morgana
  does not stream. The second reply of a turn waits both for its place on the page and for the first voice to end
- **The browser asks, with an id and never with a text.** `speech.js` sends `POST /speech/{id}` only while the visitor wants the voice
  and the browser may play it, so a voice that is off costs nothing but the welcome. The id is spent by asking: a reply is paid for once at most
- **The welcome is recorded once for everybody**, when Morgana sends it and not when a visitor asks for it. She writes it once until she
  restarts, so `VoiceService` keeps its sound by its words: new words replace the old recording, which stays only with the pages that still show
  it. Whoever listens hears it from its first word while the vendor is still making the rest. **The horn serves what is there and never makes or replaces a recording**, so playing with it costs nothing. No conversation pays for
  the welcome. A failed recording is not kept: the next welcome tries again. No other reply is ever kept, being private to its conversation
- **The horn's list is the only signal.** Ids are added as replies come and all leave when a turn is sent: an id gone from the list
  is a voice cut short, which closes the vendor's call too and is a failure to nobody: not to the log, the metrics or the traces. The horn itself on and off is a pause that resumes from the same word,
  as is the widget's panel closed and opened again
- **The words light up as they are heard**, in the colour of whoever speaks. No vendor tells which word is being said: `speech.js` counts the
  sounds each word makes, sets itself right at every pause of the voice and trusts nothing else. How letters become sounds is the `PHONETICS` of a language:
  English is the default and Italian the other one measured on real recordings, so **a new language is added only with a recording to measure it on**
- **The voice leads her page and the pen does not** while the horn is on: the book stays open where she reads and turns with her. A visitor who
  leafs on their own is left alone until they come back to her screenful
- **A page that goes away takes the voice with it**: a reload, a closed tab or a closed browser stops both the sound and the
  vendor's call. **The horn is a plain switch**: lit she speaks, unlit she does not and every press turns it over. The choice outlives the
  visit: she speaks on her own at the next one, or at the first touch of the page where the browser holds the sound back until then.
  Silent, the horn pulses in gold to tell that this Morgana can speak, at the very first visit too: only who put it out finds it still
- **Whoever wrote the reply decides its manner**: Morgana sends a `PersonalityFingerprint` with every message and once per speaker
  with the history, so a recovered reply sounds as its push would have. It stays on the server and goes to the vendor alone.
  An implementation uses the richest of its three levels that the vendor understands: Google takes the tags as a short style.
  OpenAI's models take none of them: they converse, so every word beyond the order to read tempts them to speak their own mind.
  Ollama refuses a call that carries any. A voice of Azure knows a few styles of its own at most and many know none
- **OpenAI reads through its Realtime API**, one session per reply. A single order, written in
  the client, turns a conversing model into a reader. Never heard with a real key: only a fake OpenAI has spoken
- **Ollama reads through the speech endpoint of its OpenAI-compatible API**, called by OpenAI's SDK because OllamaSharp has nothing for speech.
  The raw call is used, since the SDK's own streaming asks for events that Ollama does not send. `phonon` wants Ollama on Apple Silicon.
  Heard for real through Gradium's own `ptts-openai-server`, which takes the same call on any CPU: Ollama itself has never spoken
- **Azure Speech reads through its REST API**, called with Cauldron's own HTTP client. Microsoft's Speech SDK is a native library for each
  platform and nobody publishes an `ITextToSpeechClient` over it. The path `/tts/cognitiveservices/v1` answers on the address of a resource as on that
  of its region. `ModelId` never reaches Azure, whose voices have no model to choose: it names the family that is billed, `Neural` or `NeuralHD`.
  Never heard with a real key: only a fake Azure has spoken
- **One audio format**: every vendor's client delivers raw PCM, 24 kHz, 16 bit little-endian, mono, whatever the vendor speaks
- **The contract of a vendor is Microsoft's `ITextToSpeechClient`**, traced by its own OpenTelemetry wrapper. The fingerprint travels in the
  additional properties of the options, under its type name. It holds prose of the prompts, so the wrapper never records sensitive data
- **Cauldron knows no vendor**, neither in its code nor in its shipped settings, whose `Provider`, `Connection` and `Options`
  hold override markers that user-secrets or the environment replace. They are checked only while the voice is on
- **A vendor is a plugin**: a `MorganaTextToSpeechModel<TConnection>` in a project of its own, which brings its name, the connection
  that only it understands, the `ITextToSpeechClient` that speaks and its `voices.json`. A new one is a new project with its line in
  `Cauldron.Blazor.csproj` or a DLL dropped into a plugin directory: `LoadPlugins` finds it by its type and no code of Cauldron changes
- **A plugin is held to its contract as it loads**: one without a well-formed `voices.json` is logged and left out, which refuses startup
  only if it was the chosen one. Two plugins under the same `Provider` name refuse startup too
- **The price comes with the model**: the `voices.json` embedded in the plugin lists the models that can speak and what they cost.
  `TextToSpeechSettings.Read` lays the settings over the entry of the chosen model, key by key. While the dust of the voice is
  counted, a model priced by neither refuses startup
- **A vendor that fails is never told on the page**, whose text is whole: it goes to the Warning log and to
  `cauldron.speech.failures`. The next reply tries again
- **The voice has dust of its own**, the same coin as Morgana's, counted in memory by conversation: Cauldron has no database, so
  a restart refills it. The reply that crosses the budget is heard whole. The next one brings `SpentMessage` once in amber and takes
  the horn away while the conversation goes on in writing

## The embeddable widget

`Widget` is a static-asset Razor Class Library — no C#, no Razor, no server of its own. `Cauldron.Blazor`
references it, publishing its assets under `/widget/`; the dependency points that way because the
widget must be **served by** the Cauldron instance it embeds.

A host site of any technology integrates it with one tag and no parameters:

```html
<script src="https://your-cauldron-host/widget/morgana-widget.js" defer></script>
```

`morgana-widget.js` reads its own `src` to learn the Cauldron origin, which is what buys the
zero-parameter contract. It mounts a **closed** shadow root so host-page CSS and widget CSS cannot
reach each other, holding a launcher pill that toggles a panel with a sandboxed `<iframe>`.

**Two lifecycle rules, both dictated by Blazor Server**: the iframe is created on **first open**,
because loading Cauldron opens a circuit and pins per-visitor state on the server; it is **never
destroyed**, because that circuit *is* the conversation, so closing hides the panel instead of
unmounting. The frame allows `autoplay`, without which Morgana's voice stays blocked on another site. It is told when the panel opens
and closes, since a hidden frame would go on talking. Zero JS dependencies is deliberate — a widget cannot know the stack of the page it lands
in.

`/widget/morgana.html` is a mock third-party page carrying only the script tag, excluded from
**Release** builds along with `demo/`: a published image serves the launcher alone, since a customer
hosts the widget on their own origin where a fictitious nursery does not belong. It is styled with
**inline attributes only** — no stylesheet, no class name, no custom property — so nothing on it can
collide with the widget's CSS or inherit into its shadow root.

## Key configuration

| Section | Purpose |
|---|---|
| `Cauldron:MorganaURL` | Backend base URL for REST plus SignalR (default `https://localhost:5001`) |
| `Cauldron:Authentication:*` | `SymmetricKey` matching Morgana's entry for `Name=cauldron`, plus `Issuer` and `Audience` |
| `Cauldron:ReplyTimeoutSeconds` | How long a turn may go silent before the composer is freed with a notice (default 120). Every chunk restarts the count |
| `Cauldron:StreamingResponse:*` | `TypewriterTickMilliseconds` (15), `TypewriterTickChars` (1) |
| `Cauldron:LandingMessages` | The "warming up" lines for the sparkle loader, picked at random per session |
| `Cauldron:UnreachableMessage` | The red line that replaces the landing line while Morgana cannot be reached |
| `Cauldron:Widget:AllowedEmbedOrigins` | Origins allowed to frame Cauldron, emitted as CSP `frame-ancestors`. Empty (the default) means `'self'` only: **no external site can embed the widget until its origin is listed** |
| `Cauldron:TrustedImageDomains` | Bare host names Cauldron shows images from, over https only, emitted as CSP `img-src` beside `'self'`. An image from anywhere else is not rendered: Markdown shows its alt text and a card keeps only its caption |
| `Cauldron:Plugins:Directories` | Where the vendors of the voice are looked for, `plugins` always first |
| `Cauldron:TextToSpeech` | `Enabled` (default false), `Provider` (the name of a plugin, `AzureSpeech`, `Google`, `Ollama` or `OpenAI` today) |
| `Cauldron:TextToSpeech:Reliability` | `MaxRetries` of a call that the vendor refused (default 2) and `TimeoutSeconds`, the longest silence allowed to it, retries included (default 15) |
| `Cauldron:TextToSpeech:Connection` | What the vendor asks for. Google and OpenAI: `ApiKey`, a secret, plus `Endpoint` for an installation behind a gateway: left on its marker, the public address is called. Ollama: `Endpoint`, mandatory, plus `ApiKey` only for a server that asks for one. AzureSpeech: `ApiKey` and `Endpoint`, both mandatory |
| `Cauldron:TextToSpeech:Options` | `ModelId` and `VoiceId`, under the names the vendor serves them. AzureSpeech: `Neural` or `NeuralHD` as `ModelId`, whichever the voice is billed as |
| `Cauldron:TextToSpeech:Pricing` | Not shipped: the price of the model comes from the vendor's `voices.json`, which is empty for Ollama. `UsdPerMillionCharacters` and `UsdPerMinute` are declared here for a negotiated price or for a model that the file does not list |
| `Cauldron:TextToSpeech:DustLimiting` | `Enabled`, `BudgetPerConversation` (20) and `SpentMessage` |
| `Cauldron:OpenTelemetry:*` | `Enabled`, `ServiceName`, `OtlpEndpoint`. Metric `cauldron.security.events` counts each image withheld from a delivered reply, tagged by `security.door` (`markdown_image` or `card_image`) and `security.outcome`, never by domain: the host goes to the Warning log alone, never the whole URL. `cauldron.dust.consumed` and `cauldron.speech.failures` tell what the voice spends and when it fails. Each call to its vendor is a trace, timed by `gen_ai.client.operation.duration` too |

## The book

Morgana sits in a painted room behind an open book. **The left page is hers**: prose, signed by whoever
wrote it. **The right page is the visitor's**: what they asked, then the quick replies or the writing
hand. A card hangs beside her and leaves its name on her page, which calls it back.

- **Her face is never covered**, not by a card, a notice, a dialog or a lost circuit, at any size. That
  is why `_Host.cshtml` declares its own `#components-reconnect-modal`: without it Blazor lays an
  overlay over the whole page
- **One pair of pages per exchange**: `ChatStateService.GetSpreads()` projects the flat message list
  onto `Messages/Spread.cs`. Only the open pair is in the DOM and leafing back is state of the page
- **Blazor owns the DOM, `book.js` only watches it.** The typewriter replaces a reply's whole HTML at
  every tick, so a script that moved or split those nodes would break the renderer. `book.js` reads the
  book from a `MutationObserver` and writes only what Blazor never renders: inline styles, scroll
  positions, the `hidden` of the arrows and of the card, the content of `.stage`. `speech.js` watches the
  same way and writes the `aria-pressed` and `data-calling` of the horn and the highlight of the words being read. `animation.js` writes the two canvases of
  the room alone. The scripts share only the `voiced` class on `<body>` and two events of `speech.js`: `morgana-reads` tells `book.js` the word to
  keep in sight, `morgana-voice` hands `animation.js` the function that measures how she sounds. There is no JS interop in either direction. **Never make those attributes dynamic in Razor**
- **Morgana is the painting, moved.** `animation.js` draws the room again on the graphics card, pulled by a few units where the soft masks of
  `motion.webp` allow it: she breathes, turns her head to what she looks at and leans on the syllables of her voice. `window.webp` holds the
  window behind her with her outline, so its frames stay straight. **Every gesture has a reason on the page**: she looks at the visitor's page while they
  write, at her book while she searches and goes back to reading when left alone. In the widget her gestures are wider, since the room
  is small. While nothing happens the room is drawn half as often to spare the battery. Without WebGL 2, or for a visitor who asks for
  less motion, the painting stays still
- **No scrollbars**: `PagedView.razor` pours its content into CSS columns as tall as the page and shows
  one at a time, so text splits into screenfuls while it is still streaming, its length unknown
- **Nothing is ever wider than the page**: the screenfuls are counted by their width, so one word sticking out would shift them all.
  Long words break, those of a table only when it would not fit otherwise. A label takes two lines at most
- **No page is left empty by a card**: its pictures give their height to the words first, then grow back as far as each stays in
  its screenful. No title stands alone over an empty panel: `book.js` splits the section under it when that is too tall to follow
  whole. In the booklet a card that does not fit under the words goes to the next screenful to stay whole, unless the words
  would be left at the top of an empty page
- **Colour says who speaks**: violet for Morgana and pink for a specialist, in signature, silk and light.
  The last letters of a streaming reply wear it through the CSS Highlight API, which adds no node
- **The widget and narrow windows have a booklet of their own**, below 800px: one page held upright with
  no fold. Morgana's words take all the room and the visitor's strip at its foot what it needs. The card
  is part of the page, under the words that announce it: both cards are rendered and the stylesheet shows
  one. Her pair of arrows goes through words, card and exchanges, while the wheel
  stops at the ends of the open one. The strip has a pair of its own, shown only when the ribbons do not
  all fit: one is either whole or on the next screenful
- **The wheel stays in the widget**: when another page frames the book, only the book scrolls and the
  host page stays where it is
- **Quick reply gating**: while quick replies are unanswered or a turn is in flight the right page offers no
  writing hand. Offline, both the ribbons and the hand are shut. A spent budget takes both off the page, as does a
  welcome carrying `NoAgentsAvailable`: nothing is left there to press or to write in
- **Notices are Morgana's notes about the conversation**, hung under the hourglass at every size and dyed after
  how grave they are: amber for an advisory, dark red for a failure, violet for the spent budget, the one that
  never fades
- **The right page always says whose turn it is**: either ribbons to press or the quill glowing on its line
  when Morgana waits for the visitor's own words. A blank page reads as a finished one
- **Nothing is invented**: the line closing a specialist's engagement is a message Morgana sends, so
  it arrives and resumes like any other. A history ending on a user turn means that turn is still
  running: the composer stays shut and the wait resumes

## Build and Run

- **Target**: .NET 10, Blazor Server
- **Build**: `dotnet build` from `Channels/Cauldron/`
- **Run**: `dotnet run` from `Channels/Cauldron/Cauldron.Blazor/`, https://localhost:5002, backend required
- **Docker**: `Cauldron.Dockerfile`

## Conventions

- Behavioral concerns behind interfaces, default implementation alongside, registration in `Program.cs`
- `SignalRService` is the only component touching SignalR directly; everything else subscribes to events. `MorganaClientService`
  is the only one calling Morgana over REST
- Transient errors become `FadingMessage` banners; critical ones become persistent chat messages
- Conversation ID persists through `ProtectedLocalStorage`, encrypted by ASP.NET Core
