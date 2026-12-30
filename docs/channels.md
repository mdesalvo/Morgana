---
title: "📡 Channels"
permalink: /channels/
eyebrow: Pillar 5 of 6
tagline: "One brain, every surface: rich where it can be, plain where it must be"
lede: A channel is a mirror through which a customer sees me. Three mirrors come with me and the same conversation shines in all of them.
---

## I adapt to the mirror

A web page can show buttons, cards and an answer that appears word by word. A text message or a plain terminal cannot. My witches never have to care about the difference.

When a mirror opens a conversation, it tells me what it can show: cards or not, buttons or not, forms or not, live writing or not and the longest message it accepts. From then on I shape every answer to fit. What a mirror cannot show I turn into plain words, so nothing is lost and nothing breaks. When an answer is too long, I rewrite it shorter.

My witches write one answer. Every mirror gets the version it can show.

<div class="shots three">
{% include shot.html src="cauldron/invoice-card.jpg" caption="Cauldron: the invoice as a card with ribbons" %}
{% include shot.html src="grimoire/invoices.jpg" caption="Grimoire: the same card drawn in a terminal" %}
{% include shot.html src="rune/turn.jpg" caption="Rune: the same answer in plain words, within 500 characters" %}
</div>

## A button that asks first {#forms}

Some steps need values that only the customer can give. To order a plant my stock witch must know which plant and how many. Asking for them one message at a time is slow, so she puts the questions inside the button. She does so even when a single value is missing.

Such a button ends with three dots. Pressing it opens a small **form** with one question for each value. The answers complete the sentence that the button sends, so what reaches me is an ordinary message from the customer:

| The button | The customer answers | I receive |
|---|---|---|
| 🌱 Make a new order … | *Aloe Vera Pot* and *2* | *"I'd like to order 2 of Aloe Vera Pot"* |
| 🌱 Make a new order … | *2 roses* and, on a second row, *1 aloe* | *"I'd like to order 2 roses, 1 aloe"* |

An answer can be a text, a whole number, a day, one choice from a few or a list with a row for each item. A question that my witch can do without is marked as optional and may be left empty. All the others are needed before the form can be sent.

You write nothing for this in a witch's tome. My own rules tell her when a button needs a form. A mirror that cannot draw one loses nothing either, because there the same questions come in words.

<div class="shots two even" style="--frame: 1400 / 774">
{% include shot.html src="cauldron/form.jpg" caption="Cauldron: the form opens on the right, opposite the side where cards hang" %}
{% include shot.html src="grimoire/form.jpg" caption="Grimoire: the same questions, one at a time at the prompt" %}
</div>

## Cauldron, my mirror in the browser {#cauldron}

Cauldron is my home: a conversation written in the open book on my table, with every enchantment switched on. The left page is mine: answers appear on it as they are written, signed by the witch who wrote them, in violet when it is me and in pink when it is one of my coven. The right page is the customer's: what they asked, then silk ribbons offering the likely next step or a quill on its line when I wait for their own words. Data arrives as tidy cards hanging on the left of the room and [forms](#forms) open on the right. An hourglass in the corner shows how much [magic dust]({{ '/dust/' | relative_url }}) the conversation has left. Closing the tab loses nothing: coming back opens the book where it was left.

<div class="shots two">
{% include shot.html src="cauldron/loader.jpg" caption="While I wake up, Cauldron shows my glow and one of my little spells" %}
{% include shot.html src="cauldron/invoices.jpg" caption="Ribbons offer the next step. While they are shown, the quill rests" %}
{% include shot.html src="cauldron/order.jpg" caption="An order is confirmed with the same card and ribbons" %}
{% include shot.html src="cauldron/agent-landing.jpg" caption="A witch takes the conversation. Her signature and her colour say who is speaking" %}
</div>

### Let me speak {#voice}

I can say my answers aloud too. You lend me a voice from a cloud vendor or from a server of your own. The customer then hears me read, in Cauldron and in [my charm](#charm) alike, while the text goes on being written as always. My lips move only while I am really speaking.

<div class="shots two">
{% include shot.html src="cauldron/voice.jpg" caption="I am greeting a customer aloud. The words I am saying light up on my page" %}
{% include shot.html src="cauldron/horn.jpg" caption="My horn beside the hourglass: it calls, it plays, it rests" %}
</div>

### My horn {#horn}

A small brass horn beside the hourglass is all there is to press. The customer decides and I start silent, because nobody likes a page that talks unasked.

| The horn | What it means |
|---|---|
| **Pulses in gold** | I can speak here. Press it and you will hear me, starting from the answer on the page |
| **Lit**, with waves of sound | My voice is on. Press it and I fall silent at once |
| **Out and still** | You sent my voice away. Press it whenever you want me back |
| **Not there** | Nobody has lent me a voice or this conversation has spent its [dust for listening]({{ '/dust/#voice' | relative_url }}) |

The choice is made once: the horn remembers it for the next visit. Many browsers let no page make a sound before it has been touched. A customer who had left my voice on then finds the horn pulsing: the first touch anywhere on the page is enough and I start.

In my charm I speak only while its panel is open. Close it and I stop in the middle of a word, open it again and I go on from there.

### How I speak

- I speak in the language I am writing in: there is nothing to set. With Ollama the model you choose must know that language.
- The voice is always mine and with Google each witch bends it her own way: my accounts witch sounds formal, my gardener patient. Their tomes say how, with [voice tags]({{ '/prompts/#voice-tags' | relative_url }}).
- My words light up in my own colour as I say them. The book turns its page when my voice gets there. Whoever leafs ahead is left in peace.
- I say answers. Cards and ribbons are for the eyes.
- A new message from the customer cuts me short, as it would anyone polite.
- If the vendor does not answer, I write and say nothing of it.

### Where my voice comes from {#voice-settings}

I ship with no voice chosen. It takes a vendor, one of its models and one of its voices, with the key of a cloud vendor or the address of your own server. Azure Speech, Google, Ollama and OpenAI are the vendors I know today. On a developer's machine these settings go into Cauldron's `secrets.json`, beside the key that it shares with me. As environment variables they are the same names joined by two underscores, such as `Cauldron__TextToSpeech__Provider`.

**With Google**, whose Leda is the voice that suits me best:

```json
{
  "Cauldron": {
    "TextToSpeech": {
      "Enabled": true,
      "Provider": "Google",
      "Connection": { "ApiKey": "..." },
      "Options": {
        "ModelId": "gemini-3.8-flash-lite-tts",
        "VoiceId": "Leda"
      }
    }
  }
}
```

**With OpenAI**, through the models that it makes for conversing aloud:

```json
{
  "Cauldron": {
    "TextToSpeech": {
      "Enabled": true,
      "Provider": "OpenAI",
      "Connection": { "ApiKey": "..." },
      "Options": {
        "ModelId": "gpt-realtime-2.1-mini",
        "VoiceId": "marin"
      }
    }
  }
}
```

A model that converses would gladly say something of its own, so I order it to read my words exactly as they are written and nothing else. That leaves no room for manners: with OpenAI my witches and I all sound alike. Listen to a few answers before your customers do.

**With Azure Speech**, whose Cora is a voice of many languages:

```json
{
  "Cauldron": {
    "TextToSpeech": {
      "Enabled": true,
      "Provider": "AzureSpeech",
      "Connection": {
        "ApiKey": "...",
        "Endpoint": "https://your-resource.cognitiveservices.azure.com"
      },
      "Options": {
        "ModelId": "Neural",
        "VoiceId": "en-US-CoraMultilingualNeural"
      }
    }
  }
}
```

The key and the address are those of a Speech or Microsoft Foundry resource, as the Azure portal shows them. Its free tier, F0, is enough to try me. `ModelId` tells how the voice is billed: `Neural` for most of them, `NeuralHD` for those with `DragonHD` in their name, save the `Flash` ones. If I speak more than one language pick a voice with `Multilingual` or `DragonHD` in its name, because the others know only their own. With Azure too my witches and I all sound alike.

**With Ollama**, on a server of your own, where the voice has no bill:

```json
{
  "Cauldron": {
    "TextToSpeech": {
      "Enabled": true,
      "Provider": "Ollama",
      "Connection": { "Endpoint": "http://your-mac:11434" },
      "Options": {
        "ModelId": "phonon",
        "VoiceId": "The Snow Queen"
      },
      "DustLimiting": { "Enabled": false }
    }
  }
}
```

`phonon` speaks English and wants its Ollama on a Mac with Apple Silicon, while Cauldron can run anywhere that reaches it. `ollama show phonon` lists its voices. Here too my witches and I all sound alike. An answer longer than 4,096 characters stays in writing, because Ollama reads no more than that at once. It asks nobody for a key either: keep that server where only Cauldron can call it. If yours sits behind something that wants a key, add `ApiKey` to `Connection` and I will send it.

The dust of my voice is off here because a model on your own hardware has no price. Switch it on again before you choose a model that somebody bills you for.

In my Docker setup they are `TTS_ENABLED`, `TTS_PROVIDER`, `TTS_APIKEY`, `TTS_MODEL` and `TTS_VOICE` in `.env`. `Cauldron:TextToSpeech:Connection:Endpoint`, which is `TTS_ENDPOINT` in Docker, is the address of your Azure resource or of your Ollama. With Google and OpenAI it only serves to go through a gateway of your own: otherwise leave it alone. The switch of the dust has no name there: with a voice that has no price add `Cauldron__TextToSpeech__DustLimiting__Enabled=false` to Cauldron in `docker-compose.yml`. My voice spends [dust of its own]({{ '/dust/#voice' | relative_url }}).

> Listening sends my answers to one more vendor, unless it is an Ollama of yours. If they may hold personal data, name that vendor in your privacy notice and use a paid plan: on Google's free one the texts may be used to improve its products.
{: .warn}

### When something is wrong with my voice

Cauldron tells you every mistake in the settings at once, when it wakes up. With my voice switched off none of this is checked.

| Cauldron refuses to start because | What to do |
|---|---|
| `Provider` names a vendor that no plugin brings | Pick one of the vendors listed in the message. If yours is missing, the log above it says why its plugin was left out |
| The key, the address, the model or the voice is missing | Bring it: Cauldron ships with a placeholder in each |
| The model has no price | Fix its name or [give its two prices]({{ '/dust/#voice' | relative_url }}). If it is free, switch the dust of my voice off |
| Two plugins bring the same vendor | Keep one |

A wrong key or a voice the vendor does not have is only found out when I first speak, because trying it at every start would cost you a call. From then on nobody is left waiting: the answer stays on the page to be read, the reason goes to Cauldron's log and I try again with the next one. A call that the vendor refuses because it is busy is tried twice more, as `Cauldron:TextToSpeech:Reliability:MaxRetries` says. All of it has to happen within 15 seconds of silence, which are `TimeoutSeconds` beside it.

### Lending me a voice from another vendor {#voice-vendor}

Cauldron knows no vendor by itself. Each one is a **plugin**: a small .NET library that says how the vendor is called, what it needs and what it costs. Start from Google's or OpenAI's and write yours beside them, in `Channels/Cauldron/Cauldron.TextToSpeechModels/`:

```csharp
public class AcmeTextToSpeechModel : MorganaTextToSpeechModel<AcmeConnection>
{
    // The name you will write in Cauldron:TextToSpeech:Provider
    public override string Provider => "Acme";

    // What is missing from the settings, told when Cauldron wakes up
    protected override IEnumerable<string> ValidateConnection(AcmeConnection connection)
    {
        if (!IsSupplied(connection.ApiKey))
            yield return "ApiKey is required.";
    }

    protected override ITextToSpeechClient CreateTextToSpeechClient(
        AcmeConnection connection, TextToSpeechSettings ttsSettings, IHttpClientFactory httpClientFactory)
        => new AcmeTextToSpeechClient(httpClientFactory, connection, ttsSettings);
}

// Whatever the vendor asks for, read from Cauldron:TextToSpeech:Connection
public record AcmeConnection
{
    public string ApiKey { get; init; } = string.Empty;
}
```

- **The client that speaks** is an `ITextToSpeechClient` of Microsoft.Extensions.AI: use the one your vendor offers, if it has it, or write it. It receives a text with its options, where `PersonalityFingerprint` among the additional properties is the [manner of whoever wrote it](#giving-me-a-voice). It gives back sound as raw PCM: 24 kHz, 16 bit little-endian, mono. Microsoft marks this interface as experimental, so your project has to silence the warning `MEAI001`.
- **The price list** is a `voices.json`, embedded in the library as a resource. It is mandatory. With an empty `Voices` list the prices are yours to give in the settings:

```json
{
  "Voices": [
    {
      "Options": { "ModelId": "acme-voice-1" },
      "Pricing": { "UsdPerMillionCharacters": 10.00, "UsdPerMinute": 0 }
    }
  ]
}
```

Put the compiled library in Cauldron's `plugins/` folder or in one that you list in `Cauldron:Plugins:Directories`. Then name the vendor in `Provider`. A plugin that does not load is left out and the log says why: the others go on working.

### Hang my charm on your website {#charm}

You need not send customers to Cauldron's own page. Cauldron offers a **charm**, a widget in code: a small floating button that opens my real book on top of any page, as a booklet of its own. Hanging it takes one line in your site's HTML:

{% include shot.html src="cauldron/widget.jpg" caption="My charm opened on a shop's page, with my welcome and its ribbons" narrow=true %}

```html
<script src="https://your-cauldron-host/widget/morgana-widget.js" defer></script>
```

The line needs no parameters: it knows which Cauldron it came from. To keep strangers from borrowing me, Cauldron refuses to appear inside a site you have not named. List each site in `Cauldron:Widget:AllowedEmbedOrigins`:

```bash
Cauldron__Widget__AllowedEmbedOrigins__0=https://www.example.com
```

## Grimoire, my mirror in a terminal {#grimoire}

Grimoire is the whole Cauldron experience inside a terminal window. Cards are drawn as boxes, buttons become a list you walk with the arrow keys and answers appear as they are written. A [form](#forms) asks its questions one at a time where you type: Enter accepts an answer and Esc brings the buttons back.

<div class="shots even" style="--frame: 1073 / 386; --keep: top">
{% include shot.html src="grimoire/welcome.jpg" caption="My welcome. The arrow keys and Enter choose a button" %}
{% include shot.html src="grimoire/palette.jpg" caption="Typing / opens my list of commands" %}
</div>

| Command | Does |
|---|---|
| `/compact` | Summarises the conversation so far, to spare dust. What you see on screen does not change |
| `/export` | Saves the conversation to a file |
| `/new` | Starts a new conversation |
| `/status` | Shows the connection and the state of the conversation |
| `/help` | Explains the keys and the commands |
| `/exit` | Leaves |

## Rune, my humble mirror {#rune}

Rune shows plain text only, at most 500 characters per message. That is on purpose. It proves on every single turn that my adapting works: no buttons, no cards, answers shortened to fit. With no buttons to press, the customer writes whole sentences, such as *"I'd like to see my invoices, my customer code is P994E"*.

{% include shot.html src="rune/welcome.jpg" caption="In Rune my welcome names the subjects in words, since it cannot show buttons" %}

Rune knows the same commands as Grimoire.

## Side by side

| | Cauldron | Grimoire | Rune |
|---|---|---|---|
| Where | Browser | Terminal | Terminal |
| Live writing | ✅ | ✅ | ❌ |
| Cards | ✅ | ✅ as boxes | ❌ |
| Buttons | ✅ | ✅ arrow keys | ❌ |
| Forms | ✅ | ✅ one question at a time | ❌ |
| [Voice](#voice) | ✅ once you lend me one | ❌ | ❌ |
| Message limit | none | none | 500 characters |
| Address | `localhost:5002` | `localhost:5004` | `localhost:5003` |

## A mirror of your own

Slack, WhatsApp, a kiosk in a shop: any surface can become one of my mirrors. A channel is a small program that does four things:

1. opens a conversation and tells me what it can show
2. proves who it is with a signed token, made with a key I know and valid for 5 minutes, like every token my own mirrors make
3. sends me the customer's messages through my web API
4. shows what I send back, received either live over SignalR or as calls to a web address of its own, which my settings name in advance

Everything it needs is in one small package with no dependencies, `Morgana.Contracts`, the same one my three mirrors use. A mirror knows no magic of its own: it only shows what I send. I admit each mirror with one entry in my settings, described in [Your choices]({{ '/install/#my-mirrors' | relative_url }}).

### Drawing a form

A mirror that says it can draw forms, with `supportsForms` in its opening call, receives some buttons with a list of `fields`:

```json
{
  "id": "new-order",
  "label": "🌱 Make a new order",
  "value": "I'd like to order {quantity} of {plant}",
  "fields": [
    { "id": "plant", "label": "Which plant?", "input": "text" },
    { "id": "quantity", "label": "How many?", "input": "number" },
    { "id": "note", "label": "Is it a gift?", "input": "text" }
  ]
}
```

`input` is `text`, `number`, `date`, `choice` or `list`. A `choice` also carries its `options`. A `list` takes as many texts as the customer wants. The mirror asks every question, puts each answer in place of its `{id}` in `value` and sends me the sentence as the customer's message. A day is written as year-month-day, such as `2027-01-15`. The items of a list are separated by a comma.

A field whose `{id}` is not in `value`, such as `note` above, is optional. Its answer goes on a new line after the sentence, behind its `label`. Left empty, it is not mentioned at all.

In .NET, `Requires` of `Morgana.Contracts` tells you which fields are required and `WithFieldValues` completes the sentence for you, given the items of a list one per line.

A mirror that does not name `supportsForms` never receives a button with `fields`.

### Giving me a voice {#giving-me-a-voice}

Each message I send says how whoever wrote it sounds, in its `personalityFingerprint`:

```json
"personalityFingerprint": {
  "prompt": "Your name is Morgana... You are a patient and delicate witch...",
  "tags": [ "Patient", "Gentle", "Mysterious" ],
  "variation": -0.3,
  "speed": -0.55
}
```

Speech vendors are not all directed in the same way, so the same manner is told three times: in prose, in tags and in numbers. A mirror that speaks uses what its vendor understands and ignores the rest. A mirror that does not speak ignores it all.

- `tags` holds [the voice tags of whoever is speaking]({{ '/prompts/#voice-tags' | relative_url }}).
- `variation` goes from -1, level, to 1, vivid. `speed` goes from -1, slow, to 1, quick. Zero is the voice as its vendor made it: I stand on that scale like any of my witches.
- The history of a conversation tells it once for each witch who spoke, in `personalityFingerprints`.

`prompt` is a page of your tomes: keep it on the mirror's server, away from the customer's browser.

### Knowing that a call is mine

A mirror that receives my answers at a web address of its own can tell my calls from anyone else's. Each of them carries, as `Authorization: Bearer`, a token I sign with that mirror's own key:

| Field | What it holds |
|---|---|
| `iss` | `morgana` |
| `aud` | the mirror's name, as it announced itself |
| `exp` | five minutes after I sent the call |
| `body_sha256` | the SHA-256 of the exact bytes of the call, in base64url without padding |

The mirror checks the token with its key, then hashes the bytes it received and compares the two. A token stolen on the way therefore opens no other message. Grimoire and Rune refuse whatever does not hold. For this to work, a mirror announces itself under the same name its own tokens carry as `iss`: that name is how I find its key.

## The mirrors' own settings

Each mirror has its own small settings file. The ones you are likely to touch:

| Setting | What it is for |
|---|---|
| `…:MorganaURL` | Where I live |
| `…:Authentication:SymmetricKey` | The mirror's key. It must match the key I hold for that mirror |
| `Cauldron:Widget:AllowedEmbedOrigins` | The websites allowed to hang my charm |
| `Cauldron:TrustedImageDomains` | The sites a card may show pictures from |
| `Cauldron:TextToSpeech` | [My voice](#voice): whether I have one, who lends it, which one it is and how much a conversation may listen |
| `Cauldron:Plugins:Directories` | The folders where Cauldron looks for the [vendors of my voice](#voice-vendor). Default: `plugins` |
| `…:LandingMessages` | The little spells shown while I wake up. Write your own |
| `Rune:MaxMessageLength` | Rune's message limit: 500 unless you change it |

Here `…` stands for `Cauldron`, `Grimoire` or `Rune`.
