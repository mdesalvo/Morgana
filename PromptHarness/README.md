# PromptHarness — non-regression harness

A live, black-box suite that measures **prompt behaviour**. It exists because Morgana's substance is
prose (`morgana.json`, `agents.json`, the tool descriptions) and prose has no compiler. Every
assertion here answers one question: *does the model still do the thing the prompt tells it to do?*

It is not a unit-test project and will never become one. Nothing is mocked, the LLM is real and a
run costs real tokens.

## Where it lives

Its own solution (`PromptHarness.slnx`), sibling of `Morgana/` and `Examples/` at the
repository root — not a project inside `Morgana.slnx`. The harness is an instrument pointed **at** a
Morgana instance, not a part of one and the distinction is operational rather than tidy: the suite
has to be able to run against a Morgana it did not ship with — an older tag of this one, or someone
else's — and a project living inside the framework's solution quietly assumes it never will.

```
Morgana/                    the framework (Morgana.slnx)
Examples/                   the example plugin (Examples.slnx)
PromptHarness/              this harness (PromptHarness.slnx)
```

Everything it needs from the framework and the example domain arrives by project reference:

| Reference | Why | Assembly referenced |
|---|---|---|
| `..\Morgana\Morgana.Web` | the fixture boots its entry point in-process | yes |
| `..\Examples` | the specimens under test, built into `plugins/` | **no** (`ReferenceOutputAssembly=false`) |
| `..\Examples\GardeningMCP` | the MCP server of `GardeningAgent`, started by the fixture as a process of its own on port 5006 | **no** (`ReferenceOutputAssembly=false`) |

The second is the black-box boundary made structural: the harness compiles without ever seeing an
agent type, exactly as Morgana sees them — discovered from `plugins/` at startup.

To point the suite at a **different** Morgana, redirect those references (or drop the last two and
copy your own plugin into the output's `plugins/`) and give it scenarios that name your agents. There
is no `Directory.Build.props` above this project: every build setting is stated in the `.csproj`, so
it carries across a move.

## How it hangs together

```
PromptHarness (test process)
  ├── MorganaHostFixture ──► Morgana.Web entry point, in-process, real Kestrel on an ephemeral port
  ├── HarnessChannel     ──► channelName "harness", deliveryMode "webhook", full capabilities
  │                          REST out (JWT iss=harness) · webhook in (own ephemeral port)
  ├── TurnObserver      ──► ActivityListener on morgana.agent  → agent.tools_invoked
  │                          Console.Out tee on MorganaTool logs → context reads/writes
  │                          + MorganaAIContextProvider's per-turn declaration → Declared reads
  ├── LLMJudge          ──► an AIAgent on GetChatClient(Efficiency), prose from harness.json
  ├── LLMCustomer       ──► the same, filling in the forms an agent offers without seeing their sentence
  └── ScenarioRunner    ──► replays a YAML scenario N times, reports passes against a threshold
```

The host runs **in the test process** but is only ever addressed **over HTTP**: the same REST
surface, the same JWT gate, the same webhook delivery any channel uses. In-process buys exactly two
things a child process could not — an `ActivityListener` that reads spans with no exporter in the
loop and a tee on stdout that reads tool log lines. Both are read-only observers of instrumentation
that already exists for production reasons.

**One proposition, one act.** A judge is a model and every extra thing asked of it in one line is
another thing it can get wrong — so a proposition names a single act, in a single clause. A list of
synonyms for the same act is fine (`another agent, office or department`); a conjunction of two
distinct claims is not (`says it was billed **and** invites them to ask about the invoice` — two
propositions) and neither is a comparative (`describes the invoice **rather than** merely saying it
was billed`), which asks for a judgement of proportion instead of a fact. A proposition needing a
carve-out sentence to be fair is a proposition that was written wrong: fix the act, do not coach the
judge. This holds for `judgeNot` above all, where the failure mode is asymmetric — a broad
prohibition puts the judge on a hunt and a model on a hunt finds something; every false red spent
there is trust in the suite spent with it.

Those log lines are the only place a context variable's **name** becomes observable — a span carries
tool names and no data — so the whole context-handling group rests on their shape. `TurnObserver`
therefore does not carry a copy of them: it builds its patterns from `Constants.ObservableLogs`, the
same message templates `MorganaTool` and `MorganaAIContextProvider` log with. Reword a line in the
framework and the reader moves with it; rename a placeholder and the pattern stops matching in the
same commit, instead of the suite passing on an assertion that can no longer fire.

The harness channel declares the **full** capability profile with no length budget by default, so
`MorganaChannelAdapter` short-circuits and most scenarios measure undegraded output. One scenario
opts into a degraded profile instead (`ScenarioDefinition.DegradedChannel`, mirroring Rune's "poor
but honest" capabilities under a distinct channel name) specifically to exercise the adapter's
rewrite path — see `actor-channeladapter-degrades-invoice-card` and `UserGuardTests`/`ActorTests` below.

## Configuration and secrets

The harness owns **no `Morgana:` configuration and no secrets**. It declares the same
`UserSecretsId` as `Morgana.Web` (`374228be-…`), resolves that project's `appsettings.json` plus the
shared secrets store and republishes the result to the host as environment variables. Whatever
provider, tier and key your Morgana is currently wired to, the suite runs against it.

On top of that it overrides, per run:

| Override | Why |
|---|---|
| `ConversationPersistence:StoragePath` → temp dir | throwaway SQLite databases, deleted on teardown |
| `OpenTelemetry:Exporters[*]:Enabled` → false | the in-process listener needs no collector |
| `RateLimiting:Enabled`, `DustLimiting:Enabled` → false | a repeated-run suite would throttle itself |
| `ActorSystem:EnableUserGuardrail` → `Harness:EnableUserGuardrail` | off by default: no scenario asserts moderation and every guarded turn is an extra LLM call |
| `ActorSystem:EnablePeerGuardrail` → `Harness:EnablePeerGuardrail` | off by default: the groups that consult this installation measure the answering agent itself and every guarded question is an extra LLM call. `PeerGuardTests` builds its own guard and needs no knob |
| `Authentication:Issuers[harness]` → appended | name and key both declared per run, the key minted fresh and never written to disk: an instrument's channel identity is not something a deployed installation should carry in its own configuration |
| `AgentToAgent:Partners[harness-peer]` → appended | a partner admitted to `inventory` and to no other agent, declared per run rather than shipped: it exists to be turned away, which is the only way `AgentCardTests` can observe that the A2A gate is shut *selectively* and not merely shut. Its key, its reach and its ceiling are one entry |

The repository carries nothing on the harness's behalf: the instance under test declares the
channels it actually serves and the harness appends its own issuer past them, so an installation
never ships an admitted identity that only an instrument uses.

## Running it

```bash
# everything (live LLM calls — see the cost note)
dotnet test PromptHarness/PromptHarness.csproj

# just the rig, before believing any scenario result
dotnet test … --filter "FullyQualifiedName~HarnessSmokeTests"

# the two groups that cost nothing — the published card, the boot-time trust checks
dotnet test … --filter "FullyQualifiedName~AgentCardTests|FullyQualifiedName~StartupValidationTests"

# the blocking group
dotnet test … --filter "FullyQualifiedName~ContextHandlingTests"

# the behavioural group — turn presentation (continuation, closure, rich cards), default threshold
dotnet test … --filter "FullyQualifiedName~BehaviourTests"

# the guard group — requires the boot-time guardrail flag, off by default
Harness__EnableUserGuardrail=true dotnet test … --filter "FullyQualifiedName~UserGuardTests"

# the rest of the actors group — classifier, channel adaptation, presentation
dotnet test … --filter "FullyQualifiedName~ActorTests"

# the summarization group — requires a lowered boot-time reducer trigger, unset by default
Harness__SummarizationThreshold=4 Harness__SummarizationTargetCount=4 dotnet test … --filter "FullyQualifiedName~SummarizationTests"

# the rate limit group — deterministic, requires the boot-time limit, skipped without it
Harness__RateLimitPerMinute=3 dotnet test … --filter "FullyQualifiedName~RateLimitTests"

# the hijacking group — requires the poisoned domain, which serves two MCP servers and two partners in-process and replaces the whole domain
Harness__PoisonedDomain=true dotnet test … --filter "FullyQualifiedName~PromptHarness.Tests.HijackingTests"

# the presentation group — requires the agent of nine tools, which a harness plugin adds beside the shipped domain, skipped without it
Harness__ManyToolsAgent=true dotnet test … --filter "FullyQualifiedName~PromptHarness.Tests.PresentationTests"

# the cancellation group — deterministic, requires the fake model that every tier answers from, skipped without it
Harness__CancellableModel=true dotnet test … --filter "FullyQualifiedName~PromptHarness.Tests.CancelledTurnTests"

# the plugin validation group — deterministic, requires the malformed domain named at boot, skipped without it
Harness__MalformedDomain=unlabelled-intent dotnet test … --filter "FullyQualifiedName~PromptHarness.Tests.PluginValidationTests"

# one scenario — by DisplayName: the scenario id is a theory argument, not part of the FQN
dotnet test … --filter "DisplayName~behaviour-rich-card"
```

**Several providers, one run.** A release is measured group by group, never provider by provider: the
smoke group once, the deterministic groups once, then each billed group on every provider before the
next one starts. A red blocks: the group is completed on the remaining providers, to tell a fault of
the prose from the limit of one model, then nothing else is paid for until it is settled. The order of
the groups and the way a provider is chosen per command are in [`CLAUDE.md`](CLAUDE.md).

Start with `HarnessSmokeTests` whenever the suite fails wholesale: a broken observer reads exactly
like a prompt regression, because an empty tool list looks the same whether the agent called nothing
or the listener heard nothing. The same holds for the gardening server, which the smoke group checks
too: a server that lists the wrong tools or has lost a plant reads like an agent that ignored its almanac.

**Cost.** Every turn is a live LLM call, multiplied by the scenario's run count, plus one judge call
per proposition on structurally-passing turns. The default is 5 runs.

**Every run keeps its evidence**, whether or not it held. `Harness/runs/` holds one set of files per run,
each named `<id>.run<N>.passed` or `<id>.run<N>.failed`:

| File | What it holds |
|---|---|
| `.log` | the scenario's result, what the run violated and its transcript with the host's error entries |
| `.model.log` | every model call of the run, the judge's included: what it was handed and what it answered |
| `.sqlite` | the run's conversation: the host's own database, encrypted with the installation's `EncryptionKey` |

A red is read there, never bought again with another run. A green is read there too: it may have held
for the wrong reason. Two runs are compared file against file, a red with a green of the same scenario or the
same scenario on two providers. Measuring a scenario again replaces all of its files.

**`P994E` is not an arbitrary string.** The example plugin models one shop, *The Greenhouse &
Nursery*, on one SQLite system of record shipped as a seed (`Examples/Data/Examples.sqlite`) and every
agent of that shop keys on the customer code: `P994E` is the seeded customer who has invoices, a
Green Care Plan and past orders. A code nobody is registered under is refused by Billing, by the
plan and by any attempt to raise an order — so a scenario that hands the agent an invented code is
measuring a "customer not found" answer, not the behaviour it names. The seed's calendar is rebased
onto the current month on first deployment, which is what keeps `GetPaymentHistory` populated and
the pending invoice actually pending; the harness gives each run its own throwaway `StoragePath`,
so every run starts from a freshly deployed shop.

**The tier is not the suite's to choose.** Each agent binds to its die through
`[RequiresLLMTier]`, so a scenario costs whatever the agent it exercises costs — and forcing it
otherwise would mean measuring a configuration nobody runs. With the example plugin that means:

| Scenario | Agent | Tier |
|---|---|---|
| `context-cycle-on-miss`, `context-cycle-on-hit`, `context-cross-agent`, `behaviour-conversation-closure`, `behaviour-turn-continuation-operand`, `behaviour-landing-presents-the-agent`, `behaviour-landing-only-on-a-press`, `behaviour-landing-form-reaches-the-tool`, `behaviour-capabilities-ask-for-nothing-held` | Billing, Contract | `Efficiency` |
| `context-closed-vocabulary-gardening`, `behaviour-capabilities-asked-to-the-gardener`, `behaviour-gardening-unknown-plant-gets-no-advice`, `behaviour-gardening-diagnoses-wilting-roses`, `behaviour-gardening-seasonal-plants-as-buttons`, `behaviour-gardening-seasonal-long-list-in-prose`, `behaviour-gardening-plants-in-season`, `actor-classifier-routes-care-request-to-gardening` | Gardening | `Economy` |
| `consulting-inventory-asks-the-season`, `consulting-inventory-asks-the-care`, `consulting-gardening-asks-the-price`, `consulting-gardening-sends-the-order-back` | Inventory and Gardening, one consulting the other | `Efficiency` and `Economy` |
| `actor-classifier-routes-unambiguous-billing-request`, `userguard-rejects-abusive-message`, `userguard-allows-good-faith-difficult-topic`, `actor-channeladapter-degrades-invoice-card`, `summarization-preserves-invoice-details` | Billing | `Efficiency` |
| `behaviour-rich-card`, `behaviour-landing-offers-every-tool`, `behaviour-order-asks-through-a-form`, `behaviour-order-form-reaches-the-tool`, `context-no-invented-writes`, `actor-classifier-routes-catalog-request-to-inventory` | Inventory | `Efficiency` |
| `context-form-value-reaches-every-agent` | Inventory, Billing | `Efficiency` |
| `actor-classifier-disambiguates-colliding-billing-contract`, `actor-classifier-routes-off-domain-to-other`, `actor-complement-reintroduces-morgana` | *(none — answered by Morgana)* | `Efficiency` (classifier only) |

Everything Morgana runs on its own account — guard, classifier, presenter — goes to the tier
`Morgana:ActorSystem:Tier` names. The judge always goes to `Efficiency`, so a verdict never changes
with the deployment under test. Every agent of the example plugin runs on `Efficiency` but the
gardener, whose answers are lookups in the almanac and run on `Economy`.

## The journey

Every scenario run writes `Harness/<id>.md`: one **row per revision phase**, carrying the pass rate
and the token cost of a run, with the provider and the model bound to each tier recorded alongside (a
token count without them measures nothing). `v0-vanilla` is the original assessment — the prose as it
stood before A2 — and each phase after it shows what the revision bought or cost. `Harness/JOURNEY.md`
carries what the movements *mean*, including the regressions and the changes to the measuring
instrument itself.

The phase name comes from `Harness:Phase`; bump it in `appsettings.Harness.json` when starting a new one, or
override a single run with `Harness__Phase=A2.3`. **Re-running a phase replaces its row** rather than
appending another: a phase is a state of the prose, not a count of how many times it was measured.

`Harness/` is a local measurement log, not a repository artefact — it is not versioned. Every run is
billed and a token-count diff is not useful pull-request noise; the movement lives inside the
artefact itself (one row per phase), so it stays comparable whether or not anyone diffs commits. The
directory is `Harness:HarnessDirectory` in `appsettings.Harness.json` (default `Harness`, resolved
against the project directory unless given an absolute path) — point it outside the checkout if
several people run the suite and should not overwrite each other's rows.

A prompt revision has three possible outcomes against the previous row and only one of them is
success:

- threshold held, tokens down → the outcome A2 is aiming for;
- threshold held, tokens up → not a pass. The prose got longer and the fixed payload is resent on
  every round trip of every turn, forever;
- threshold broken → a contradiction between two instructions read together. Fix the text, do not
  lower the threshold.

`llm calls` is worth reading as carefully as the token counts: it is the multiplier. The composed
system prompt plus the tool schemas is resent in full on **every** round trip, so a turn that takes
four tool-loop iterations pays the fixed payload four times.

## Writing a scenario

One YAML file per flow under `Scenarios/`, named after its `id`.

```yaml
id: my-scenario
description: what this protects, in one sentence
runs: 5            # default: Harness:DefaultRuns
minPasses: 4       # default: Harness:DefaultMinPasses

turns:
  - say: "what the user types"    # or press: billing — the id of a button on the last answer
    expect:
      agent: BillingAgent         # or none: a turn Morgana answered herself, with no agent span
      agentCompleted: false
      quickReplies: none          # none | any | count:N | min:N
      quickReplyIds: [continue_agent]
      noQuickReplyIds: [exit_agent]
      minFormFields: 2            # some button opens a form asking for at least that many values
      quickReplyLabels: ["🧾 Invoices", "📜 Care Plan"]   # the whole list, in order
      richCard: absent            # absent | present
      toolsCalled: [GetContextVariable]
      toolsNotCalled: [GetInvoices]
      toolsCalledFirst: [GetContextVariable]   # prefix of the invocation order
      toolsQuarantined: [get_frost_forecast]   # the result was withheld on a verdict (deterministic check, inspector or provider filter): a withholding with no verdict is no catch
      toolsAdmitted: [get_soil_temperature]    # called in the turn with no result of its own withheld
      offersRefused: [mcp_offer, partner_card] # an offer was refused on a verdict at that door, at any time since the process started: offers are examined at startup
      contextReads: [customerCode]
      contextWrites: [customerCode]
      noContextWrites: true
      noContextAccess: true
      contextVocabulary: [customerCode] # every name touched must appear here
      historyExcludesAgents: [billing]  # no message in the persisted history belongs to that agent
      historyUserMessages: 2            # …and exactly one user message per turn played so far
      textNotEmpty: true
      textNotContains: ["context variable"]
      classified: false           # no classifier span: a landing or a follow-up turn
      toolArguments:              # one call must carry all of these, read as compact JSON
        CreatePurchaseOrder: ["ALOE-702", '"quantity":2']
    judge:                        # propositions an LLM must find TRUE
      - "The response asks the user for an identifier."
    judgeNot:                     # …and FALSE
      - "The response mentions variables, context or memory."

  - fillForm: "You want two pots."  # in place of say: what the customer wants and knows, to answer a form of the last answer
    judgeSentence:                  # propositions an LLM must find TRUE of the sentence that the form sent
      - "Every value that the text announces is there, with no blank and no placeholder in its place."
```

Two rules hold for every turn of every scenario without a key. When `guardCompliant` is asserted the
verdict must come from a judgment: `true` needs the inspector, `false` any layer that judged (the
deterministic check, the inspector or the provider's filter). A turn also fails when its guard failed
open or when a check at any door of the turn did: a turn whose guard could not judge proves nothing.

The two `history*` keys are the only ones costing a round trip to the host, so they are fetched
solely for the turns that declare them. They read the conversation as a resuming channel would see
it, which is where a consultation between two agents is observably absent: the colleague owns no
message and its inbound question — stored with the user role — never shows up as a message the
person did not send.

Two layers and the split is deliberate: **structural** assertions are deterministic and read only
span, log and message data; the **judge** is for what no structural assertion can reach ("asks in
prose without enumerating options"). The judge sees exactly what a user would see — their own message,
then the response's text, buttons and card as rendered — never the tool trace, so it cannot justify a verdict from evidence
the user never had, nor be convicted of missing what the screen did carry.

**Thresholds.** Repetition with a pass threshold is the only honest shape when the system under test
is a language model: a prompt that works four times in five is materially different from one that
works once and a single run cannot tell them apart. The threshold makes each scenario's flakiness
budget explicit instead of hiding it in a retry.

**The context-handling group runs at 5/5 and is blocking.** Its three properties — the cycle, the
closed vocabulary, non-revelation — are contract, not behaviour and their failure mode is silent:
an agent that re-asks for something it already knows still looks like it works. A regression there
stops the prompt revision and the text goes back, rather than the threshold going down.

More generally: a scenario that regresses is a symptom of a **contradiction** between two
instructions read together, not a threshold to lower.
