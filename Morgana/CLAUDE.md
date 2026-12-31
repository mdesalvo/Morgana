# Morgana — Multi-Agent Multi-Channel Conversational AI Framework

## Before writing any C#

**Load the `code-commentation` skill first, in full, at the start of every coding activity in this
repository** — before the first edit, not after it and again in any later turn that resumes coding.
Unconditional: a new file, a refactor and a single changed statement alike. Having read it earlier in
the session does not waive it. The observed failure mode is exactly that — writing first, then
retrofitting comments once somebody points at an uncommented body.

## Where the rationale lives

This file is the map: what exists, where it is, what breaks if you get it wrong. It is deliberately
not the argument. **Every design decision is argued in the code of the type that carries it**: the
doc says what, the body says why — `Records.cs`, `Constants.cs`, each service, each actor,
`Program.cs`'s numbered sections. Before changing something whose reason is not obvious, open that
type and read the comment where the decision acts: the reason is there, in more detail than this
file could hold.

## What is Morgana

A conversational AI framework on **.NET 10**, **Akka.NET** (actor model) and **Microsoft.Agents.AI**.
It orchestrates specialized agents that classify, route and resolve user inquiries, with content
moderation, shared context, tool calling and channel adaptation.

Domain experts model agents **declaratively** — prompt in JSON, tool contracts on a thin C# class —
package them as plugin DLLs and the framework handles orchestration, streaming, persistence, guard
rails and observability.

## Design Philosophy — agents are prose, not code

The framework code (Akka pipeline, tool loop, intent routing, channel adaptation) is not where
day-to-day work happens. A domain agent *is* its prompt configuration — its entry in `agents.json`
read together with the global policies in `morgana.json`. Building or tuning an agent is ~95%
authoring **clear, non-contradictory, precise prose**: every sentence is dispositive — an instruction
an LLM executes, not documentation.

The characteristic defect is not an exception, it is a **logical contradiction** between two
instructions read together — typically **emergent and non-local**: one clause in the agent against
one in the global policies. Prefer structural fixes over point patches: state a unifying doctrine
high in the policy order (low `Priority`, so it renders first) and let the specific policies read as
instances of it. That shrinks the contradiction surface instead of chasing symptoms.

Two things *outside* the prose can sabotage a correct prompt and are worth ruling out first because
they are invisible from `agents.json`:
- **Model tier** — a dense, layered prompt needs a capable model; `Economy` amplifies
  contradiction-following failures where `Efficiency` would not.
- **Rendering / channel code** — a rich-card leaf showing raw `**` is a Razor bug in Cauldron,
  unfixable from any prompt.

**Never lower a harness threshold to make a scenario pass.** A regression there is a contradiction in
the text; the text is what goes back.

## Solution Structure

```
Morgana/
  Morgana/                      # working directory
    Morgana.Contracts/          # zero-dependency wire contracts (NuGet)
    Morgana.AI/                 # core framework library (NuGet)
    Morgana.AI.LanguageModels/  # LLM providers, one plugin each (NuGet): Anthropic, AzureOpenAI, Google, Ollama, OpenAI
    Morgana.Web/                # ASP.NET Core host
    Directory.Build.props       # shared build settings, version, dependencies
  Channels/                     # Cauldron (Blazor), Grimoire (rich TTY), Rune (poor TTY)
  Examples/                     # example plugin: Billing, Contract, Inventory, Gardening agents and GardeningMCP
  PromptHarness/                # live non-regression harness (xUnit v3)
  Alembic/                      # Blazor authoring workbench: AI interview to a whole domain
```

**Eight solutions, one per unit.** Only the framework's own projects live in `Morgana.slnx`; the
plugin, the channels, the harnesses and the workbench each stand alone and reach it by project
reference. That is what keeps every one of them replaceable by a customer's own.

### Morgana.AI

| Folder | Purpose |
|---|---|
| `Abstractions/` | `MorganaActor`, `MorganaAgent`, `MorganaTool`, `MorganaLanguageModel`, `MorganaHostedAgent` (the `AIAgent` publishing an intent over A2A, with its session and the session store that decides which conversation an inbound A2A request is served on) |
| `Actors/` | `ConversationManagerActor`, `ConversationSupervisorActor`, `GuardActor`, `ClassifierActor`, `RouterActor` |
| `Adapters/` | `MorganaAgentAdapter` (agent builder, peer-consultation surface), `MorganaToolAdapter` (tool to `AIFunction`), `MorganaChannelAdapter` (rich to plain degradation) |
| `Attributes/` | `[HandlesIntent]`, `[RequiresLLMTier]`, `[ProvidesToolForIntent]`, `[UsesMCPServer]`, `[ConsultsAgent]` |
| `ChatClients/` | `IChatClient` decorators: `DustAccountingChatClient`, `ContentFilterChatClient` |
| `Interfaces/` · `Services/` | Every service contract and its default implementation |
| `Providers/` | `MorganaAIContextProvider` (context variables plus the shared registry), `MorganaChatHistoryProvider` |
| `Records.cs` | Every immutable record: actor messages, configuration, DTOs |
| `Constants.cs` | The glossary: **every literal that is a contract between two parties who cannot see each other**, `PromptProperties` included. Deliberately absent: log text, prompt prose, `IConfiguration` keys. The test is a *resolver*, not a mention |
| `Telemetry.cs` | The activity source and the meter, holding their own span and attribute glossary |
| `morgana.json` | Framework prompts: Morgana, Classifier, UserGuard, ToolGuard, PeerGuard, Presentation, ChannelAdapter |

### Morgana.Web

| File | Purpose |
|---|---|
| `Program.cs` | Full DI wiring. **Deliberately linear and un-extracted** — the boot *order* is load-bearing (plugins before the registry's checks, the actor system after DI, cards projected before Kestrel binds) and reading it top to bottom is the only thing that declares it |
| `Extensions/A2APublicationExtensions.cs` | `AddMorganaA2A` / `MapMorganaA2AAsync` — the one feature whose halves must straddle `builder.Build()` |
| `Controllers/MorganaController.cs` | REST at `api/morgana`: the conversation |
| `Controllers/CommandController.cs` | REST at `api/morgana`: the command catalogue and its execution. Reaches no actor |
| `Filters/ChannelAuthenticationFilter.cs` · `KnownConversationFilter.cs` · `CommandAdmissionFilter.cs` · `ConversationLimitsFilter.cs` | The REST gates as MVC filters. Their `Order` on each action is the gate order |
| `Hubs/MorganaHub.cs` | SignalR at `/morganaHub` |
| `Filters/PartnerAuthenticationFilter.cs` | The partners' auth gate on the A2A JSON-RPC endpoints: the channels' token validation, narrowed to the partners admitted to each agent, fail-closed. The card endpoint stays open by design |
| `Services/PluginLoaderService.cs` | Two passes over the plugin directories: `LoadAgents` loads every assembly and reports the agents, `LoadLanguageModels` returns the providers that `Program.cs` registers |
| `Services/KestrelHostAddressService.cs` | Reports the address Kestrel actually bound, so a card names a callable endpoint with nothing configured |
| `Services/SignalRChannelService.cs` | Pushes messages and stream chunks over SignalR |

## Architecture

### Actor hierarchy (per conversation)

```
ConversationManagerActor       # entry point, lifecycle, channel metadata
  ConversationSupervisorActor  # FSM orchestrator
    GuardActor                 # content moderation
    ClassifierActor            # intent classification
    RouterActor                # intent to agent routing, then the domain agents
```

Actor naming: `/user/{suffix}-{conversationId}`. Agent identifier: `{agent_name}-{conversation_id}`.

### Turn pipeline (FSM states)

1. **Idle** — waits for `UserMessage`. A press of one of Morgana's buttons on the last answer the
   channel delivered skips 2 and 3: the turn lands on that intent's agent. The button's
   sentence asks what the agent can do, so the model answers it through `PresentCapabilities`
2. **AwaitingGuardCheck** — LLM policy check. Fail: rejection, stay idle
3. **AwaitingClassification** — LLM classification, falling back to `"other"`. *Skipped when an
   active agent exists.* Candidates colliding within `IntentCollisionThreshold` divert here: a
   disambiguation quick reply goes straight to the user and the turn returns to Idle. A request no
   agent claims is answered by the router with Morgana's presentation without greeting and every
   intent's button
4. **AwaitingAgentResponse / AwaitingFollowUpResponse** — the agent runs its tool loop and streams.
   The wait here is a budget on **silence**, not on the turn: every chunk renews it and so does
   `AgentStillWorking` on updates carrying no text — without it a consultation reads as a dead agent
5. Back to **Idle** — the response is forwarded through `IChannelService`, followed by Morgana's own
   closing line (`AgentExitMessage`) when an agent signalled completion

### REST API

| Endpoint | Method | Purpose |
|---|---|---|
| `conversation/start` | POST | Validates `ChannelMetadata` (required), settles it on record, then creates the manager actor |
| `conversation/{id}/end` | POST | 404 if unknown; stops the conversation's actors, where any are running |
| `conversation/{id}/resume` | POST | 404 if unknown; read-only, reports the active agent and the dust level |
| `conversation/{id}/message` | POST | Auth, 404 if unknown, then rate limit, then dust budget, then `UserMessage` |
| `conversation/{id}/history` | GET | 404 if unknown; `ConversationHistoryResponse`, empty while nobody has spoken |
| `conversation/{id}/command` | POST | Auth, 404 if unknown, 400 for an unknown name or a missing confirmation, rate limit, dust budget, then runs it; the outcome arrives over the channel |
| `commands` | GET | `CommandCatalogResponse`: every `ICommand` registered in DI. The framework publishes `/compact` |
| `health` | GET | Actor system liveness |

Every endpoint but `health` authenticates through `ChannelAuthenticationFilter` (Bearer JWT, fail-closed).

### Multi-turn and shared context

An agent stays in service by default and is remembered as `activeAgent`, so later messages skip
classification. It hands the conversation back by calling `SetTurnEnding`, unless the same turn shows
quick replies, a rich card or the agent's presentation, which always await an answer. `MorganaAgent`
appends Morgana's escape pair (`EscapeQuickReplies` in `morgana.json`) under the buttons the model emits,
or alone under a card or a presentation that came without them: only a farewell and an answer awaiting
free text go without it. A press of its
exit hands the conversation back whatever the model emitted, so the exit can never loop.

Tool parameters marked `Shared: true` route their values into a conversation-scoped `shared_context`
registry (first-write-wins, `INSERT OR IGNORE`). Every agent merges it at the start of each turn, so
a `customerCode` given to Billing reaches Contract without re-asking.

### Inter-agent consultation (A2A)

`[ConsultsAgent("billing")]` becomes one more `AIFunction` in the declaring agent's tool list, named
`consult_{intent}`. Underneath it is the A2A protocol end to end, on Microsoft's own stack. A second
argument names a **partner** publishing that colleague — `[ConsultsAgent("shipping", "acme")]`
becomes `consult_acme_shipping`. Where a colleague runs is deployment; the prose never says.

What must be known before touching it:

- **Publication is whole or nothing.** With `Morgana:AgentToAgent:Enabled`, *every* agent here is
  published, whether or not a sibling consults it — what an installation offers is what it can
  answer, never a side effect of its own topology. Switched off, **nothing** is stood up: no hosted
  agent, no route, no card, not one extra prompt token.
- **The gate is the partner, never the topology.** An agent that must not be answerable by a caller
  is kept from it by that partner's `InboundPolicy`, never by declining to publish it.
- **A caller is a channel or a partner, never both.** `Morgana:Authentication:Issuers` holds channels
  (who carries people); `Morgana:AgentToAgent:Partners` holds partners (who carries agent work).
  There is no `Type` field: what a caller is follows from the list its key was found in. A name in
  both is startup-fatal. This installation's own ring signs under the reserved issuer `morgana`,
  with a key coined at every start and configured nowhere.
- **The card is read before anything is signed**, so it may only send this installation where it
  already was: every advertised interface must share the origin the card was fetched from.
- **Two types exist only to reconcile one mismatch** — A2A hosting wants one long-lived agent per
  name, Morgana's agents are per-conversation actors. `MorganaHostedAgentSessionStore` decides which
  conversation an exchange is served on: a partner's is namespaced under the issuer the filter
  proved, never the `contextId` the caller wrote. `MorganaHostedAgent` owns no model and `Ask`s the
  actor the router would have reached.
- **Only the asking side remembers.** The answering side runs on an ephemeral session that
  nothing is written to. The asking side keeps the `consult_*` call and its result in its own history, as it
  keeps those of any tool: they are what its answer rests on when a later turn returns to it.
- **Nothing is served on credit.** Behind this door a request reaches an agent with none of the
  guard, classifier and channel rate limit a user's path goes through, so `IPeerAdmissionService`
  bounds how many conversations a partner may **open** — the one limiter that **fails closed**. What a
  partner asks is read first by the `PeerGuard`, which fails closed too.

Everything else — the two-phase resolution, the middleware guards, what an answer costs and how it
settles, the card's security literals — is argued in `ConfigurationAgentDirectoryService`,
`MorganaAgentAdapter`, `MorganaHostedAgent`, `PartnerAuthenticationFilter` and `Program.cs` section 9.5.

OTel: a `morgana.consultation` span nested under the answering agent's work.

## Service Layer

Extension points follow one pattern: interface in `Interfaces/`, default implementation in
`Services/`, registration in `Program.cs`.

| Service | Interface | Purpose |
|---|---|---|
| `LLMClassifierService` | `IClassifierService` | LLM intent classification; falls back to `"other"` at confidence 0, marked as a classification error |
| `LLMGuardRailService` | `IGuardRailService` | LLM policy check on the user's message, deterministic check on tool results, `ToolGuard` inspection of every tool result and of what MCP servers and partners offer: an MCP server's tools (examined at startup and again whenever its listing changes) and a partner's card. `PeerGuard` judgment of a partner's question. Answers `IsServerAvailableAndSecure` and `IsPeerAvailableAndSecure` before every external call. Every door **fails closed**: what no guard could judge is refused, the user's message included |
| `LLMPresenterService` | `IPresenterService` | Welcome message and its reintroduction, in Morgana's personality; the buttons are the intents' own. Never throws |
| `CommandRegistryService` | `ICommandRegistryService` | Publishes every `ICommand` in DI to the channels' palettes; a clashing name or an option declared twice is fatal |
| `CompactHistoryCommand` | `ICommand` | `/compact`: folds the active agent's history on the record, reporting a progress widget. Like every command, it works with its own DI stack and never enters the turn pipeline |
| `ConfigurationPromptResolverService` | `IPromptResolverService` | Two-tier resolution: framework prompts from `morgana.json`, domain from `agents.json`. Throws if one ID is declared in both |
| `ConfigurationPromptComposerService` | `IPromptComposerService` | Assembles everything the model reads: the fenced two-layer prompt, tool descriptions, the per-turn held-context declaration, the colleagues declaration, a colleague's question |
| `ConfigurationPersonalityFingerprintService` | `IPersonalityFingerprintService` | How each speaker sounds, for the channels that give Morgana a voice: the two personalities, the `VoiceTags` of the two JSON files and two numbers. Composed once at startup with no model. Refuses a tag outside `PersonalityTag` or one declared twice |
| `ConfigurationAgentDirectoryService` | `IAgentDirectoryService` | Both halves of A2A discovery, plus `ValidateTrustConfiguration` and `ValidatePublishedAddress` |
| `EmbeddedAgentConfigurationService` | `IAgentConfigurationService` | Merges every plugin's `agents.json`. Refuses a duplicated intent or prompt id, `other` and the seven framework prompt ids. Its refusals are fatal |
| `HandlesIntentAgentRegistryService` | `IAgentRegistryService` | Discovers agents by attribute; bidirectional intent validation; validates `[ConsultsAgent]` |
| `ConfigurationLanguageModelService` | `ILanguageModelService` | Builds the three tiers, each on the registered provider it names; the framework actors run on `ActorSystem:Tier` |
| `ProvidesToolForIntentRegistryService` | `IToolRegistryService` | Discovers tools; warns on orphans; errors on duplicates |
| `MCPClientRegistryService` | `IMCPClientRegistryService` | MCP connection pool keyed by URI or `stdio:{command}`. A client the library reports ended is replaced; only discovery is retried, never a tool call |
| `SQLiteConversationPersistenceService` | `IConversationPersistenceService` | Per-conversation SQLite: encrypted session BLOBs, the shared-context registry |
| `SQLiteRateLimitService` | `IRateLimitService` | Sliding window per minute, hour and day. **Fails open** |
| `SQLiteDustLimitService` | `IDustLimitService` | Owns **every** dust question asked anywhere — no caller does the arithmetic itself. Thresholds 70%, 90%, lockout. **Fails open** |
| `SQLitePeerAdmissionService` | `IPeerAdmissionService` | Conversations a partner may open per hour. The one ledger that is not a conversation's (`morgana-peers.sqlite`). **Fails closed** |
| `JWTAuthenticationService` | `IAuthenticationService` | HMAC-SHA256, issuer whitelist, audience, lifetime |
| `HistoryReducerService` | *(factory)* | Builds `MorganaChatReducer` from config; `null` means "hand the LLM everything" |
| `MorganaChatReducer` | `IChatReducer` | Replaces MEAI's summarizer, which drops every function-call message — so a tool-driven agent's summary reported, accurately for its view, that no tool ran |
| `AdaptingChannelService` | `IChannelService` | Decorator: degrade through `MorganaChannelAdapter`, then dispatch by `deliveryMode` |
| `ChannelMetadataStore` | `IChannelMetadataStore` | The one owner of a conversation's channel: normalises the handshake, persists it and refuses a conversation without one. Leaf singleton, so concrete transports read it without a DI cycle |

## LLM providers and tiers

`ConfigurationLanguageModelService` is the one `ILanguageModelService`. **Three tiers, each with its own provider**:
`Economy`, `Efficiency`, `Performance`, from the cheapest model to the most capable. All three are
always declared and filled, whether or not an agent uses them. **There is no cross-tier fallback**.
The framework actors run on the tier `Morgana:ActorSystem:Tier` names, mandatory; `Efficiency` serves
ordinary agents; `Performance` is reserved for agents whose author declares an existential need for
deep reasoning, never a nice-to-have upgrade.

**Morgana.AI knows no vendor.** A provider is a `MorganaLanguageModel<TConnection>` in its own
plugin under `Morgana.AI.LanguageModels/`, carrying its SDK beside it in `plugins/`. Morgana.Web
references none of them: it registers what `LoadLanguageModels` finds, so the providers an
installation can name are the ones deployed. A host without the loader (Alembic, the harness) registers them by hand. What
only a vendor knows stays in its plugin: the connection record it binds from the tier's `Connection`
section, the catalogue of its models (the `models.json` it must embed: each model's output ceiling and its price, which the base class alone converts into dust), `ValidateOptions` and
`IsContentFilterRefusal`, the one place where a provider's own refusal of the content is
told apart from a failure. A refusal reported as Microsoft.Extensions.AI's `ChatFinishReason.ContentFilter`
needs no override: every tier's chain raises it as `ContentFilterRefusalException`, which the base recognises.

`Morgana:LanguageModels:Tiers` is a JSON **object keyed by tier name**, so env-var overrides merge per tier. Each
entry carries `Provider` (a registered provider's name, any casing), `Connection` (bound by that
provider alone, with `Morgana:LanguageModels:Reliability` laid under it: a tier declaring `TimeoutSeconds` or `MaxRetries` itself is refused), `Options` and `Pricing`. Those two have **the shape of a `models.json` entry**,
`Records.ModelDefinition`: the catalogue entry is laid under the tier's keys and the result is bound
and validated once, so the tier inherits its model's price and ceiling and overrides any of them key
by key. That is how a local Ollama model, a cloud-hosted deployment or a negotiated discount gets
priced. `Options` mirrors the tunable part of `ChatOptions` (`Records.ModelOptions`, `ModelId` alone
mandatory); provider-specific keys go in its `AdditionalProperties`.

Two consumption modes: `CompleteWithSystemPromptAsync` (stateless, always on the framework tier) and
`GetChatClient(tier)` / `GetMorganaDust(tier)` (an agent's own `[RequiresLLMTier]`).

## Agent Authoring

1. **Intent** in `agents.json`, Intents array: Name, Description, Label, DefaultValue
2. **Prompt** in `agents.json`, Agents array: ID matching the intent, Target, Instructions,
   Personality, Formatting, Territory
3. **Agent class** extending `MorganaAgent`, with `[HandlesIntent("x")]` **and** `[RequiresLLMTier]`
   (mandatory, validated at startup). The constructor only hands `MorganaAgentAdapter` to the base, which builds the agent
4. **Tool class** (optional) extending `MorganaTool`, with `[ProvidesToolForIntent("x")]`. Every public
   method is a tool, `[Description]` on it and on each parameter. Constructor `(ILogger, Func<ToolContext>)`
5. **Or MCP** — `[UsesMCPServer(...)]`, repeatable, tools discovered at runtime
6. **Colleagues** — `[ConsultsAgent("otherintent")]`, once each, validated at startup
7. **Package as a plugin DLL** into `plugins/`

## Tool System

Every agent gets the **base tools** of `Abstractions/MorganaTool` (`GetContextVariable`, `SetContextVariable`,
`SetTurnEnding`, `SetQuickReplies`, `SetRichCard`, `PresentCapabilities`) plus its domain tools.

**An agent presents itself with the buttons that the code decides.** Up to eight tools, `PresentCapabilities`
hands the model one `PresentationButton` per tool with the `label` and the `value` still to be written and
`SetQuickReplies` takes back those words alone: a renamed, reordered or added part never reaches the user.
A presentation carries no form, since what a step needs is asked for once it is chosen. Past eight tools
the agent sums up its tools in words and `SetQuickReplies` lets no button through in that turn.

A parameter resolving an *input* declares a scope through `[ToolParameter]`: `Request` (asked of the user), `Context`
(looked up before being asked) or `SharedContext` (the same, from the registry every agent reads). A parameter carrying a value the model itself authors declares none.
**Neither scope carries a parameter-level template** — the lookup-before-asking rule lives in P0 and
in `ToolDescriptionContextGuidance` and a per-parameter restatement is the only form of it paid on
every round trip. `Scope` still decides whether the *tool* gets its template.

Parameter descriptions reach the model **only** through the JSON schema, via
`AIJsonSchemaCreateOptions.ParameterDescriptionProvider`. MCP tools never pass through
`MorganaToolAdapter`: they arrive carrying their server's schema and Morgana adapts nothing. They
enter last, so one whose name collides, in any case, with a tool of Morgana or of the domain, with
the `consult_` prefix or with another MCP tool is refused.

**What a tool RETURNS is prose too and it is the one layer with no declared precedence** — it
arrives mid-turn from outside the composed prompt. So a return value states **facts** (what was
written, what this response does and does not carry) and never instructs behaviour. A tool that needs
the agent to behave a certain way is asking for a line of domain `Instructions` or for a global
policy where it holds for every domain. The rule is stated on `MorganaTool` itself, where a plugin
author reads it.

## Prompt Architecture

Two layers in `ComposeAgentInstructionsAsync`:
1. **Framework** (`morgana.json`): Target, Personality, GlobalPolicies, Instructions, Formatting
2. **Domain** (`agents.json`): Target, Personality, Instructions, Formatting

**The fences are load-bearing.** Both layers carry the same four section labels, so an unfenced
composition shows `[TARGET]` twice with nothing saying which is which. **The labels are the
composer's**: `Constants.SectionLabels` puts them in front of each section through
`Records.Prompt.Labeled` wherever a prompt is composed, so no JSON writes them and none can be forgotten. The headers and footers are
`Constants.PromptFences`, **not** configuration: they are one design, substitutable only by
replacing `IPromptComposerService` itself. The tool-result guard refuses a result forging them.

**The domain layer's subordination is total, which is what makes it cheap.** An agent restating a
framework rule is not reinforcement, it is a second voice claiming the same authority. A domain agent
says the least and the most specific possible. Anything it says that a global policy already says
belongs deleted; where two agents need the same sentence, that is a policy gap to be filled **above**,
never a repair below.

A domain prompt carries a fifth authored section, **`Territory`, never composed into its own
prompt**: it is the one section whose reader is another agent and it travels out on the A2A card.

### `morgana.json` structure

The `Morgana` prompt's `AdditionalProperties` carry two sibling arrays and **which of the two an
entry is follows from the array it lives in**, never from a field inside it:

- **`GlobalPolicies`** — P0-P8, rendered into every agent's prompt in `Priority` order:
  ContextHandling, QuickReplyDoctrine, TurnEnding, SessionContinuation, ToolUsage,
  ToolGrounding, MandatoryTextualResponse, RichCardUsage, PeerConsultation. `QuickReplyDoctrine` (P1)
  is the master rule the other quick-reply policies instantiate. `PeerConsultation` (P8) is the
  **only conditionally rendered** one — an agent outside the A2A topology never pays for it — and
  sits last so it names the policies it suspends instead of forward-referencing them.
- **`Injections`** — templates, not rules: prose with a single splice site each, never rendered among
  the policies where they would instruct against nothing. No `Priority`: each is fetched by name.
  `ToolDescriptionContextGuidance` (into a tool's own description), `HeldContextDeclaration` (per
  turn, the variables the session holds — a *fact* rather than a rule),
  `ColleaguesDeclaration` (closing a peer-capable agent's instructions),
  `PeerConsultationDeclaration` and `PeerConsultationGuardrail` (in front of a colleague's question),
  `QuarantinedToolResult` (in place of a tool result the guard withheld — a fact as well).

A third property, **`VoiceTags`**, sits beside them and in each agent's entry of `agents.json`: how the speaker
sounds, never composed into any prompt. Each speaker declares the whole of its own manner and inherits nothing: only an
agent that declares none sounds like Morgana.

Every injection opens with a **bracketed all-caps label at the head of its first line** — the idiom
the prompt layers already use for `[TARGET]`. A template arrives spliced into somebody else's text,
so where it begins has to be visible without being read. What may share that line is the block's own
**datum** (`((context_parameters))`, `((held_variables))`); prose and anything of any length go under
the label.

The splice sites form a **ladder**: a parameter description is read once the model is already
invoking the tool, a tool description when it weighs the tool, the per-turn injection before any tool
is weighed at all — which is where an agent activated mid-conversation would otherwise fail.

The other framework prompts: **Classifier** (JSON `{intents:[{intent,confidence}]}`, ranked; owns the
`other` complement, which no domain declares), **UserGuard** (`{compliant, violation}`),
**ToolGuard** (same shape, on an external tool's result), **PeerGuard** (same shape, on a partner's question),
**Presentation**, **ChannelAdapter**. The three guards share one doctrine of malice verbatim and differ only in
the forms of their attack vector, the user, the agents and tools or a partner; `FrameworkPromptTests` keeps the
shared sentences identical.

## Channel Abstraction

```
concrete transports (SignalR, Webhook, ...)   one per deliveryMode
  IChannelServiceFactory                      per-conversation dispatch
    AdaptingChannelService                    registered as IChannelService
ChannelMetadataStore                          leaf singleton, read by both
```

**Handshake**: at start the client announces `ChannelMetadata` — `ChannelCoordinates` (channelName
plus deliveryMode) and `ChannelCapabilities`. The controller rejects a missing or unserved
`deliveryMode`, then `ChannelMetadataStore` settles it before `start` answers: coordinates trimmed
and lowercased, capabilities turned into what Morgana will actually send (a channel too short for
rich features loses them, one whose messages will need adapting loses streaming), then persisted.
Every reader takes that record as is, with no channel rule of its own.

**Surviving a restart**: a conversation is served from its record, never from which endpoint reached
this process first. The channel is read back by the store, the active agent by the supervisor at its
first turn, so a client that only reconnected its transport carries on where it was. `resume` sets
nothing up: it only tells a returning client what to redraw.

**A delivery that fails is repaired by the side that sees it fail.** A SignalR push to an empty group
is lost without a trace on Morgana's side, so the client catches up from the history when it comes
back. A webhook POST that fails is seen by Morgana, which delivers it again for about half a minute.
A reply is dated identically on the push and in the history (`RecordedTimestamp`), which is what lets
a catch-up tell a missed reply from one already shown.

**Adaptation** (`MorganaChannelAdapter.AdaptAsync`): short-circuit if it fits the budget, then an
LLM-guided rewrite, then a Markdig template fallback. Never throws.

**The fingerprint** (`PersonalityFingerprint`) tells a channel with a voice how the speaker sounds. `AdaptingChannelService`
puts it on a message only once adapted, since the adapter hands the whole message to a paid model. The history carries one
per speaker beside the messages, never on each of them. Its prompt is prose of the system prompt: a channel keeps it on its server.

## Persistence

Per-conversation SQLite at `{StoragePath}/morgana-{conversationId}.sqlite`, schema version in
`PRAGMA user_version` (currently 7), idempotent initialization. A database left by 1.0.0 (version 6) is brought up to date as it is opened, in one transaction.

| Table | Purpose |
|---|---|
| `morgana` | One row per participant, AES-256-CBC encrypted: each agent's `AgentSession`, plus Morgana's own, holding messages alone. `is_dirty` marks a row rewritten behind its agent, which reads it again at its next turn; a turn saved in between keeps the rewrite |
| `rate_limit_log` | Sliding window |
| `channel_metadata` | The persisted handshake |
| `shared_context` | Cross-agent variables, first-write-wins |
| `dust_budget` · `dust_usage_log` | Lifetime budget, per-charge attribution |

**A user's phrase is Morgana's when no agent is active and the active agent's otherwise; an answer
belongs to whoever wrote it.** So the phrase is saved at ingress, before the guard. The copy the
routed agent keeps for its model carries `morgana:context_only`. Chrome enters no row: the fading
banners, the typing indicator. Morgana has a row without being an agent — see
`IConversationPersistenceService`, which alone knows how a row encodes its messages.

History retrieval decrypts each row, applies a user-facing filter, merges chronologically and reads
each answer's quick replies and rich card as they were recorded on delivery, beside its text: Morgana's
own answers are stamped exactly as an agent's are (`StampDeliveredAnswer`).

## Authentication

JWT, per-issuer trust. A channel self-issues (own `iss`, audience `morgana.ai`, HMAC-SHA256);
`JWTAuthenticationService` peeks `iss`, finds that issuer's entry and validates with **its** key — so
leaking one channel's key does not compromise the others. Unknown issuers are rejected.

**Onboarding a channel**: an `Issuers[]` entry whose `Name` equals the channel's `iss` and whose
`SymmetricKey` matches its signing secret. A webhook channel also lists its `CallbackOrigins`: Morgana
delivers to no other origin and follows no redirect, as it calls a partner only at its declared url.
Every webhook POST carries a JWT signed with that same key (`Morgana.Contracts.WebhookAuthentication`:
issuer `morgana`, audience the channel, the body's SHA-256), so a webhook channel's `channelName` must be
its own `iss`: that name is how Morgana finds the key to sign with.
**Onboarding a partner**: one `Partners[]` entry carrying
name, url, the shared key and one policy per direction. Three switches nest: `Enabled` on the
partner, then `OutboundPolicy.Enabled`, then `InboundPolicy.Enabled`.

## Observability

Spans `morgana.turn`, `morgana.guard`, `morgana.classifier`, `morgana.router`, `morgana.agent`, with
`agent.tools_invoked` carrying tool names and **never** arguments. HTTP Activity context arrives as
an `ActivityLink`. Metric `morgana.dust.consumed` tagged by role, beside MEAI's `gen_ai.usage.*`.
Metric `morgana.security.events` counts what happens at every guarded door, tagged by door, outcome
and the layer that decided (`GuardVerdictSource`), a fail-closed included; a withheld tool result is
also an event on the span of its turn. **Never a tool name on the metric**: an MCP server chooses its
names. Exporters configured under `Morgana:OpenTelemetry:Exporters`.

## Startup Validation

Eleven checks, each fatal, all guarding one failure shape: **a topology that validates cleanly and then
fails or opens, silently.**

1. Every configured intent has an agent and every agent an intent
2. Every agent declares `[RequiresLLMTier]`
3. Every `[ConsultsAgent]` names a reachable colleague and no two fold to one function name
4. Tools: warn on orphans, error on duplicates for one intent; every tool and parameter carries its `[Description]`, a context parameter is a `string`, no domain tool takes a base tool's name
5. Plugin `agents.json` files merge with no duplicated intent or prompt id and none declares `other`
   or a framework prompt id
6. All three tiers declared, each naming a registered provider and carrying a `Connection`, none with a provider, model or used connection field left on its placeholder, each tier's model priced once its `models.json` entry and the tier's own `Pricing` are laid over each other, an Anthropic tier carrying an output ceiling, no provider registered twice, `ActorSystem:Tier` naming a tier
7. Every admitted issuer — channel, partner and the ring alike — carries a name and a key of at least 256 bits, never a placeholder, while no name is admitted twice; every channel's `CallbackOrigins` is a bare http(s) origin
8. `ValidateTrustConfiguration`: each `Partners[]` entry names somebody once, does something, is coherent per open direction and carries a key that can sign
9. `ValidatePublishedAddress`: `PublicUrl`, where declared, is absolute, on a bearer-carrying scheme and names one interface
10. Every prompt's `VoiceTags` are different ones of `PersonalityTag`
11. `ConversationPersistence` names a `StoragePath` and a 256-bit `EncryptionKey`, neither left on its placeholder

A check refuses by throwing an `InvalidOperationException` that names the fault: `Program.cs` prints that message alone and exits with code 1.

**Where they run matters**: a refusal is a *startup* refusal only because `Program.cs` resolves the
configuration and registry services immediately after building the container. Left lazy, the same
fault reaches a user as a conversation that never answers, on a host that passed its health probe.

## Key Configuration (`appsettings.json`)

| Section | Purpose |
|---|---|
| `Morgana:LanguageModels:Reliability` · `:Tiers` | `TimeoutSeconds` and `MaxRetries`, declared once and laid under every tier's connection; the three tiers: provider, connection and model of each |
| `Morgana:AgentToAgent` | `Enabled`, `MaxRoundsPerTurn`, `PublicUrl` (declared only where a binding cannot answer for the address), `Partners[]`. Consultation waits are one **ladder** derived from `ActorSystem:TimeoutSeconds`, stated once in `Records.PeerConsultationWaits` |
| `Morgana:ActorSystem` | `Tier` (the framework actors' tier, mandatory), `TimeoutSeconds`, `EnableUserGuardrail`, `EnableToolGuardrail`, `EnablePeerGuardrail`, `MaxToolResultLength`, `IntentCollisionThreshold` |
| `Morgana:AdaptiveMessaging` | `EnableStreamingResponse`, `RichFeaturesMinLength` |
| `Morgana:ConversationPersistence` | `StoragePath`, `EncryptionKey` (AES-256, base64, 32 bytes) |
| `Morgana:RateLimiting` · `:DustLimiting` | Limits and their authored error messages. A model's price lives in its provider plugin |
| `Morgana:Authentication` | Audience and `Issuers[]` — **channels only** |
| `Morgana:HistoryReducer` · `:OpenTelemetry` · `:Plugins` | Summarization, exporters, plugin scan directories |

Sensitive values carry the `_SECURE_OVERRIDE_` placeholder; real values arrive through User Secrets
or environment variables.

## Build and Run

- **Target**: .NET 10, C# latest (uses C# 14 `extension` blocks)
- **Build**: `dotnet build` from the solution root
- **Run**: `Morgana.Web` (https://localhost:5001) plus `Cauldron` (https://localhost:5002) and
  `Examples/GardeningMCP` (http://localhost:5006), where `GardeningAgent` finds its tools
- **Harness**: `dotnet test PromptHarness/PromptHarness.csproj` from the repo root — live LLM calls,
  on-demand only. Start from `--filter "FullyQualifiedName~HarnessSmokeTests"` to verify the rig
  before believing any scenario result.
- **Alembic**: `dotnet run` from `Alembic/` (https://localhost:5005); needs no Morgana instance
- **Docker**: `docker compose up` starts Morgana, Cauldron and the gardening MCP server, which shares
  Morgana's network namespace so the agent's `localhost` address holds there too. The TTY channels are profile-gated
  because Spectre.Console must own stdin and stdout — one at a time, via
  `docker compose run --rm --service-ports --use-aliases grimoire`. `--use-aliases` is mandatory: without it
  the webhook callback fails DNS resolution. Alembic is profile-gated too, for the unrelated reason
  that it joins no network: `docker compose --profile authoring up alembic`

## Conventions

- Actor messages are immutable records in `Records.cs`; every cross-party literal is a `Constants` member
- Actors use `Tell`, never `Ask` (streaming) and `Become()` for FSM transitions
- A tool is a public method of its tool class and its attributes are its only declaration
- Prompts resolve by ID: the seven framework ids or an intent name
- Rich cards use polymorphic JSON with a `type` discriminator
- Handing the conversation back is signalled out-of-band by a tool, never by a token inside the response text
- Channel names are normalized to lowercase at ingress
- **Invariant culture everywhere**: every host sets it as its first statement and library code
  (`Morgana.AI`, `Morgana.Terminal`) still passes `CultureInfo.InvariantCulture` or
  `StringComparison.Ordinal` wherever it formats, parses or compares. A build with
  `-p:AnalysisModeGlobalization=All` reports no CA1304, CA1305, CA1310 or CA1311
