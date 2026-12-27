---
name: model-catalog-update
description: Brings the catalogues of Morgana up to date with the vendors' official lineups and prices: the models.json of her provider plugins and the voices.json of the text-to-speech plugins of Cauldron. Use when the user says things like "update the model catalogue", "aggiorna il catalogo dei modelli", "refresh the model prices", "are our model prices current?", "check the price of the voice", "aggiorna i prezzi della voce", "aggiorna il catalogo delle voci", "update voices.json".
---

# model-catalog-update

Every provider plugin embeds a mandatory `models.json` listing the models it serves with their
prices and their output ceiling. `MorganaLanguageModel` reads it, turns those dollars into dust and
lays each entry under the tier that runs the model, so a tier inherits both and overrides them key by
key. A tier whose model is priced neither by its provider's `models.json` nor by its own `Pricing` does
not start. An Anthropic tier left without a ceiling does not start either. Keeping the files
current is periodic maintenance: vendors add models, change prices and ceilings, end promotions and
retire models.

The voice of Cauldron spends the same dust. Its vendors have a catalogue of their own, `voices.json`, which
follows [rules of its own](#the-voice-of-cauldron). A run covers the models and the voices unless the user
asks for one of them alone.

## Scope

| Plugin | File | Official sources |
|---|---|---|
| Anthropic | `Morgana/Morgana.AI.LanguageModels/Anthropic/models.json` | https://platform.claude.com/docs/en/about-claude/pricing · https://platform.claude.com/docs/en/about-claude/models/overview · https://platform.claude.com/docs/en/about-claude/model-deprecations · `GET https://api.anthropic.com/v1/models/<id>` (the ceiling) |
| Google | `Morgana/Morgana.AI.LanguageModels/Google/models.json` | https://ai.google.dev/gemini-api/docs/pricing · https://ai.google.dev/gemini-api/docs/models · https://ai.google.dev/gemini-api/docs/deprecations · `GET https://generativelanguage.googleapis.com/v1beta/models/<id>` (the ceiling) |
| OpenAI | `Morgana/Morgana.AI.LanguageModels/OpenAI/models.json` | https://developers.openai.com/api/docs/pricing · https://developers.openai.com/api/docs/deprecations · `https://developers.openai.com/api/docs/models/<id>` (the ceiling) |
| Ollama | `Morgana/Morgana.AI.LanguageModels/Ollama/models.json` | https://ollama.com/pricing · https://ollama.com/api/tags (the cloud lineup) · `POST https://ollama.com/api/show` with `{"model": "<name>"}` (the capabilities of one model) |

Ollama's catalogue holds only the **cloud models** that ollama.com hosts and bills per token. A local
model costs nothing to Ollama's account, so it is never catalogued and a tier running one declares its own
`Pricing`, zero or the deployment's hosting cost. The same holds for any provider that hosts models
under names its customers choose (Azure OpenAI deployments, for instance). A deployment that needs a model before
the next release catalogues it or pays a negotiated price declares `Pricing` on its tier too: the
catalogue is the default that such a tier overlays. Where a source URL has moved, follow the vendor's redirect. Prices,
ceilings and model ids come only from these official sources, never from memory, third-party
aggregators or gateways.

## What is catalogued

A model enters a file only when all of these hold:

- it is **generally available to the public**: never a preview, experimental or early-access
  model (an id or a label carrying `preview` or `exp`), never one behind a limited-access program
  (Claude Mythos, for instance), never one whose vendor reserves it to verified organizations;
- it is a **text chat model** that can serve a tier: no audio, live, TTS, transcription, image,
  video, music, embedding, moderation, robotics or search-specialized variants;
- it **supports function calling**, as the vendor's own model page states: every agent turn closes
  with a tool call. For Ollama the statement is `/api/show`: its `capabilities` hold both
  `completion` and `tools`;
- it is **not retired** on the vendor's own API. Ollama publishes no deprecation page: a model that
  `/api/tags` no longer lists or `/api/show` no longer finds counts as retired;
- the vendor publishes its **input, output and cache-read prices**. A model listed without a
  cache-read price is not catalogued: the OpenAI `-pro` models, for instance. Ollama is the
  exception for the cache-read column alone: a `-` there means the model reads no prompt at a
  discount, so its cache read is its input price. A `-` in Ollama's input or output column keeps
  the model out.

A model enters under its official name alone (`claude-haiku-4-5`, `gpt-6-luna`): never a dated
snapshot id or any other alias of it. For Ollama the official name is the one on the pricing page
(`gemma4`, `gpt-oss:120b`), whatever parameter size ollama.com serves behind it: Ollama bills a
family at one price. The name must also be one that ollama.com answers to, which `/api/show` proves:
where the pricing page name is refused there, the model enters under the one name that `/api/tags`
lists for that family (`mistral-large-3:675b`). Never the `:cloud` or `-cloud` form that a local daemon uses (`gemma4:cloud`, `gpt-oss:120b-cloud`):
the plugin prices that form under the catalogue name by itself. Never a version tag either
(`deepseek-v4-pro:0813`).

## How an entry is written

Each entry of `Models` is one line with the shape of a tier's own `Options` and `Pricing`, prices in
US dollars per million tokens:

```json
{ "Options": { "ModelId": "claude-sonnet-5-5", "MaxOutputTokens": 128000 }, "Pricing": { "InputUsdPerMillion": 2.00, "OutputUsdPerMillion": 10.00, "CacheReadUsdPerMillion": 0.10, "CacheWriteUsdPerMillion": 4.00 } }
```

Beside `Models` the file carries `LastUpdate`: the UTC moment the file was last reconciled with its
vendor's sources, written `yyyy-MM-ddTHH:mm:ssZ`.

```json
{
  "LastUpdate": "2026-11-07T11:22:33Z",
  "Models": [ … ]
}
```

`Options:ModelId` is matched against a tier's `ModelId` with its exact casing and appears once per
file. An entry carries no other option than `MaxOutputTokens`: sampling and reasoning are the
deployment's choice. The ceiling is the model's own maximum output, as its vendor states it:

- Anthropic: `max_tokens` of `GET /v1/models/<id>`;
- Google: `outputTokenLimit` of `GET /v1beta/models/<id>`;
- OpenAI: the "Max output tokens" of the model's page, since its models API carries no ceiling;
- Ollama: none. Neither `/api/show` nor the pricing page states one and a model's output is bounded by
  its window, so an Ollama entry never carries `MaxOutputTokens`.

The two API calls are free and need a key of the vendor: read it from where the deployment keeps it
and never print it.

The prices follow these rules:

- **standard processing**: never batch, flex, priority, fast or regional uplifts;
- **the peak price** where the vendor discounts some hours: Ollama's `(Off-Peak)` rows are never
  read, since a tier is billed around the clock and dust has one price;
- **the shortest prompt band** where the vendor prices by prompt length (Claude Haiku 5.5 up to
  100,000 tokens, Gemini up to 200,000, OpenAI up to 272,000 at the time of writing);
- **the price in force once a promotion ends**, when the vendor states it. A promotion with no
  stated later price keeps its current price: the report says so;
- **text input** where the vendor prices modalities apart;
- **cache write** at the lifetime that the plugin's client asks for:
  - Anthropic: the 1-hour write, since `MorganaAnthropicClient` caches for an hour;
  - OpenAI: the 30-minute write, OpenAI's default, where the vendor bills one; otherwise the input price;
  - Google: 1.25 times the input price on the Gemini 4 models (`gemini-helium` included), the rate in force from January 12, 2027;
    the input price on the earlier ones, whose implicit caching bills no write;
  - Ollama: the input price, since ollama.com bills no write.

JSON carries no comments, so these choices are stated in the `<remarks>` of each plugin's
`{Provider}LanguageModel` class. If a client changes the cache lifetime that it asks for, the
cache-write column of that whole file changes with it and so do those remarks.

## The voice of Cauldron

Every vendor that can speak for Morgana is a plugin of Cauldron with a mandatory `voices.json` embedded in it. It is
maintained like a `models.json` and for text-to-speech models alone:

| Plugin | File | Official sources |
|---|---|---|
| AzureSpeech | `Channels/Cauldron/Cauldron.TextToSpeechModels/AzureSpeech/voices.json` | https://azure.microsoft.com/en-us/pricing/details/speech/ (a script fills in its figures) · `GET https://prices.azure.com/api/retail/prices?$filter=contains(productName,'Speech') and armRegionName eq 'westeurope'` (the same figures as data) |
| Google | `Channels/Cauldron/Cauldron.TextToSpeechModels/Google/voices.json` | https://ai.google.dev/gemini-api/docs/pricing · https://ai.google.dev/gemini-api/docs/models · https://ai.google.dev/gemini-api/docs/deprecations |
| OpenAI | `Channels/Cauldron/Cauldron.TextToSpeechModels/OpenAI/voices.json` | https://developers.openai.com/api/docs/pricing · https://developers.openai.com/api/docs/deprecations · `https://developers.openai.com/api/docs/models/<id>` |

The `voices.json` of the Ollama plugin lists cloud models alone, since a model on an installation's own server has no price. It is empty for
as long as https://ollama.com/pricing lists no cloud model that speaks: check it with https://docs.ollama.com/capabilities/speech.
The `voices.json` of the AzureSpeech plugin lists no model but the two families that Azure bills apart, under the names of its price page: `Neural`
is the meter `S1 Neural Text To Speech Characters` and `NeuralHD` is `Neural HD Text to Speech Characters`. Both charge by the character alone.
A `voices.json` under `Channels/Cauldron/Cauldron.TextToSpeechModels/` that this table does not name belongs to a vendor added
since: find its official pages, update the file with the rest and add its row here.

A model enters a file only when all of these hold:

- it is **generally available to the public** and **not retired**, by the same rules as the models;
- it is a **text-to-speech model**: never transcription, live, translation, music or a chat model that also emits audio.
  OpenAI is the exception: its plugin speaks through the Realtime API, so its file lists the models of the `gpt-realtime` family
  that carry no deprecation notice, never the `gpt-live`, `gpt-audio`, translation or transcription ones;
- it **answers the API that the plugin's `ITextToSpeechClient` calls**, streaming its sound. A model that only
  another API of the vendor serves would be priced but never heard;
- the vendor publishes **the price of its sound**.

It enters under its official name alone, never a dated snapshot or an alias. The voices themselves (Leda, for instance) are not
listed, since a vendor charges the same for all of them. A vendor whose voices have prices of their own is a
question for the user.

Each entry of `Voices` is one line, in the vendor's family order. `Options:ModelId` is matched with its exact casing, appears
once per file and is the only option. `LastUpdate` follows the rule of `models.json`:

```json
{
  "LastUpdate": "2026-12-26T11:54:51Z",
  "Voices": [
    { "Options": { "ModelId": "gemini-3.8-flash-lite-tts" }, "Pricing": { "UsdPerMillionCharacters": 0.25, "UsdPerMinute": 0.018 } }
  ]
}
```

A file that is missing, is not valid JSON, has no `Voices` array, holds an entry without a name or names a model twice
leaves its whole plugin out of Cauldron. As for a tier, the `Pricing` that an installation declares wins over the file key by key.

The price follows the rules above for standard processing and for promotions. Cauldron measures
characters and minutes of sound because it can count them for any vendor, so a price in tokens is converted:

- `UsdPerMinute` = audio output price per million tokens × tokens per second of audio × 60 ÷ 1,000,000.
  Google states 25 tokens per second on the pricing page, beside the price of the model: $12.00 gives 0.018.
  The rate comes from that page alone, since audio that a model listens to is counted at another one;
- `UsdPerMillionCharacters` = text input price per million tokens ÷ 4, the characters that a token of
  English holds on average: $1.00 gives 0.25. It weighs about one hundredth of a reply, so the estimate is enough;
- **OpenAI** counts 20 tokens per second of the audio that it makes (one every 50 ms, stated in its guide on realtime costs): $20.00 gives
  0.024. The transcript comes with the sound and is charged as text output, so its characters cost the text input and the text
  output prices together: ($0.60 + $2.40) ÷ 4 gives 0.75;
- a vendor that charges by the character or by the minute gives its price as it is and leaves the
  other at zero. Both at zero refuse startup when the voice and its dust are on.

Cauldron ships with no vendor, model or voice chosen. **The ones that the docs and the `.env` templates give as an
example are never changed by this skill**: they were chosen by ear. A retirement of that model or of the one in
use is reported with its date and the suggested replacement.

A new model or price also touches the section on the voice of `docs/dust.md`, which lists the models with their prices,
the date they hold from and how many answers of 600 characters the default budget buys.

## Procedure

1. Read the current `models.json` of each plugin and `voices.json` of each vendor in scope.
2. Fetch every official source above and build, per vendor, the list of models that qualify with
   their prices and ceilings. For Ollama, call `/api/show` once for every model that the pricing
   page lists: it needs no key. For the voices, read the text-to-speech models and convert their prices.
3. Compare the two and sort every difference into one of four groups:
   - **new**: a qualifying model missing from the file;
   - **repriced**: a catalogued model whose price or ceiling changed, including a promotion that ended;
   - **leaving**: a catalogued model that the vendor has retired, no longer lists or retires within
     the next 15 days. A later retirement date is not reported;
   - **not catalogued**: a model seen on the sources but excluded by the rules above, with the rule.
4. Apply **new** and **repriced** to the files, keeping the vendor's family order. Set `LastUpdate`
   to the current UTC time in every file that was compared with its sources, whether or not its
   models changed. Set it also in every file that gains or loses a model, even when only that model was
   looked up: it says when the catalogue last changed or was last known to match the vendor. The `<remarks>`
   of each plugin class must stay true (vendor, band, cache-write lifetime): where one changes, the
   edit follows the `code-commentation` skill.
5. Bring `docs/dust.md` in line with the files, since it repeats them for whoever installs Morgana:
   - in "The price lists", the table of each vendor: same models, order, ceilings and prices as its `models.json`, with the number
     of models and the date of `LastUpdate` in its `<summary>`. The table above them counts the models of each vendor too.
     Azure OpenAI has an empty catalogue on purpose, so it has no table;
   - in "Each level has its own exchange rate", the prices of the three example models, the tokens that one dust buys and
     the worked call below it. The example of a negotiated price is computed on a listed price as well;
   - in "The dust of my voice", the models that speak with their prices.

   A model removed in the next step leaves these tables too. The models that the page takes as examples change only when they
   leave the catalogue: the report says so.
6. **Never remove a leaving model on your own.** Report each one with its retirement date and the
   vendor's suggested replacement, then agree with the user on what to do: remove it now, keep it
   until its date or keep it.
7. Check the tiers that the deployment uses: read the `ModelId` of each tier in the User Secrets
   of `Morgana.Web` (never print a key) and report any tier whose model is leaving or no longer
   priced, since that tier will refuse to start. Do the same for `Cauldron:TextToSpeech` in the User
   Secrets of Cauldron: a model that is leaving or no longer listed refuses startup unless it declares its own `Pricing`.
8. Build `Morgana/Morgana.slnx` and run
   `dotnet test PromptHarness/PromptHarness.csproj --filter "FullyQualifiedName~PromptHarness.Tests.LanguageModelTests"`
   from the repository root. It calls no model. `LanguageModel_The_dust_of_a_tier_is_its_models_price_converted`
   pins the dust of Claude Sonnet 5.5: a repricing of that model changes the test too.
9. Where a `voices.json` changed, build `Channels/Cauldron/Cauldron.slnx`. No test reads that file, so start Cauldron once per
   model that is new or repriced, from `Channels/Cauldron/Cauldron.Blazor`. Startup calls no vendor and the key is a made-up one:

   ```bash
   env ASPNETCORE_ENVIRONMENT=Production ASPNETCORE_URLS=http://localhost:5099 \
     Cauldron__Authentication__SymmetricKey=$(openssl rand -base64 32) \
     Cauldron__TextToSpeech__Enabled=true Cauldron__TextToSpeech__Provider=Google \
     Cauldron__TextToSpeech__Connection__ApiKey=none Cauldron__TextToSpeech__Options__VoiceId=any \
     Cauldron__TextToSpeech__Options__ModelId=<model> \
     timeout 8 dotnet run --no-build --no-launch-profile
   ```

   `Now listening` means that the catalogue was read and prices the model. `Failed to load` or `cannot start` names what is wrong.
10. Report, as one table per vendor, the four groups with old and new prices and the source of
   each, then the voices in a table of their own with the vendor's price beside the converted one. State
   every promotion read and every judgement call. Do not commit: the user decides.
