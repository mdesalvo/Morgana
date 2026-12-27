"use strict";

/*
 * Morgana as she speaks: her voice, her lips, her lids and her gaze.
 *
 * The pages belong to Blazor, so this script watches the letters appear and never edits them. All it writes is the #face canvas,
 * which lies between the painting and the lights that book.js casts over both. It also writes the state of the horn that turns her voice on
 * and marks the words she is saying, telling book.js which one it is: the page is turned there.
 * The horn is on the page only where Morgana has a voice: without it her lips never move and no sound is ever asked for.
 */
(() => {
    const calm = matchMedia("(prefers-reduced-motion: reduce)");
    const find = selector => document.querySelector(selector);

    /* ----- The letters: her eyes go to them while they come ----- */

    // How much of the reply is on the page and when its last letter came.
    let writtenLetters = 0, lastLetterAt = -Infinity;

    // The class is watched too: a reply that stops streaming brings the count back to none, so the first letter of the next one is heard.
    new MutationObserver(() => {
        const letters = find(".book > .left .streaming .message-text")?.textContent.length ?? 0;
        if (letters > writtenLetters) lastLetterAt = performance.now();
        writtenLetters = letters;
        listenToHorn();
        // The typewriter has just replaced the words that were lit: they are lit again before the page is painted.
        followVoice();
    }).observe(document.body, { subtree: true, childList: true, characterData: true, attributes: true, attributeFilter: ["class", "data-speech"] });

    /*
     * ----- Her voice -----
     * The horn lists the ids of the replies that may be heard. Each is asked for once, in order, then played while it is
     * still arriving. An id that leaves the list belongs to a turn that is over: she stops, as anyone interrupted does.
     */
    // What every vendor's client delivers: 24000 samples a second, 16 bit, one channel.
    const RATE = 24000;
    // Sound kept ahead of the ear at the start, so that a late piece does not break a word. Seconds.
    const HEAD_START = .15;
    // The visitor's choice outlives the page. A browser that keeps nothing for a framed page still lets it be made each time.
    const CHOICE = "morgana.voice";
    const recall = () => { try { return localStorage.getItem(CHOICE); } catch { return null; } };
    const remember = choice => { try { localStorage.setItem(CHOICE, choice); } catch { } };

    let choice = recall(), isPanelOpen = true, hasVoiceFailed = false, horn = null, offeredIds = [], reply = null;
    let audio = null, meter = null;
    const askedIds = new Set(), waveform = new Float32Array(1024);

    // The browser holds the sound back until the visitor has touched the page, so wanting her voice is not yet hearing it.
    const isVoiceOn = () => choice === "on" && audio?.state === "running";
    const isVoiceHeard = () => !!horn && isPanelOpen && isVoiceOn();
    // A lit horn is a promise that she speaks, so it is lit by the sound itself and not by the choice alone. Until then it
    // calls, telling whoever has not sent her away that this Morgana can speak.
    const showHorn = () => {
        horn?.setAttribute("aria-pressed", isVoiceOn());
        horn?.toggleAttribute("data-calling", choice !== "off" && !isVoiceOn());
    };

    function listenToHorn() {
        const currentHorn = find(".voice-btn");
        if (currentHorn !== horn) {
            horn = currentHorn;
            // Ready before her first words, where the browser allows it without a touch.
            if (horn) openAudio();
            showHorn();
        }
        const ids = horn?.dataset.speech.split(" ").filter(id => id) ?? [];
        if (ids.join() === offeredIds.join()) return;
        offeredIds = ids;
        if (reply && !ids.includes(reply.id)) hush();
        speakNext();
    }

    // Tells the page that a voice leads it, so that the book stays where she will start reading instead of running after the pen.
    const tellTheBook = () => document.body.classList.toggle("voiced", isVoiceHeard() && !hasVoiceFailed);

    // Silence is a pause and not an end: what was paid for goes on from the same word when she is wanted back.
    function openAudio() {
        if (choice !== "on" || !isPanelOpen) return audio?.suspend();
        if (!audio) {
            audio = new AudioContext({ sampleRate: RATE });
            // However late the browser lets the sound out, that is when the horn lights up and she says what is on the page.
            audio.addEventListener("statechange", () => { showHorn(); speakNext(); });
            meter = new AnalyserNode(audio, { fftSize: waveform.length });
            meter.connect(audio.destination);
        }
        return audio.resume();
    }

    async function speakNext() {
        const id = offeredIds.find(id => !askedIds.has(id));
        if (!id || reply || !isVoiceHeard()) return;
        askedIds.add(id);
        const spoken = reply = {
            id, request: new AbortController(), sources: new Set(), volume: new GainNode(audio), endsAt: 0,
            pieces: [], seconds: 0, isWhole: false, effort: [], pauses: [], quietFrames: 0, power: 0, samples: 0, text: null, readTo: 0
        };
        const reading = setInterval(followVoice, 50);
        spoken.volume.connect(meter);
        try {
            const response = await fetch(`speech/${id}`, { method: "POST", signal: spoken.request.signal });
            if (!response.ok) throw new Error(`Morgana's voice answered ${response.status}`);
            await play(response.body.getReader(), spoken);
            spoken.isWhole = true;
        } catch {
            // Her words are on the page already: they are left to be read and the next reply tries again.
            if (!spoken.request.signal.aborted) hasVoiceFailed = true;
            tellTheBook();
        }
        // All has arrived but not all has been heard.
        const lastSource = [...spoken.sources].pop();
        if (lastSource && !spoken.request.signal.aborted) await new Promise(heard => { lastSource.addEventListener("ended", heard); spoken.request.signal.addEventListener("abort", heard); });
        clearInterval(reading);
        if (reply !== spoken) return;
        reply = null;
        followVoice();
        speakNext();
    }

    async function play(reader, spoken) {
        // A piece may end halfway through a sample: its odd byte opens the next one, or all that follows would be noise.
        let oddByte = [];
        for (let piece = await reader.read(); !piece.done; piece = await reader.read()) {
            const bytes = new Uint8Array(oddByte.length + piece.value.length), count = bytes.length >> 1;
            bytes.set(oddByte);
            bytes.set(piece.value, oddByte.length);
            oddByte = bytes.slice(count * 2);
            if (!count) continue;

            const buffer = audio.createBuffer(1, count, RATE), samples = buffer.getChannelData(0), view = new DataView(bytes.buffer);
            for (let i = 0; i < count; i++) samples[i] = view.getInt16(i * 2, true) / 32768;
            // Weighed before it is played: once it starts, the browser may take the samples back.
            weighVoice(spoken, samples);
            const source = new AudioBufferSourceNode(audio, { buffer });
            source.connect(spoken.volume);
            // Each piece starts where the one before ends. After a gap the head start is taken again.
            if (spoken.endsAt < audio.currentTime) spoken.endsAt = audio.currentTime + HEAD_START;
            source.start(spoken.endsAt);
            spoken.pieces.push({ at: spoken.endsAt, from: spoken.seconds, seconds: buffer.duration });
            spoken.seconds += buffer.duration;
            spoken.endsAt += buffer.duration;
            spoken.sources.add(source);
            source.addEventListener("ended", () => spoken.sources.delete(source));
            hasVoiceFailed = false;
        }
    }

    function hush() {
        reply.request.abort();
        // Paused, its clock stands still and the farewell below would wait to be heard until she is wanted back, turns later.
        if (audio.state !== "running") reply.volume.disconnect();
        // Lowered in a few hundredths of a second: cut dead, the sound would click.
        reply.volume.gain.setTargetAtTime(0, audio.currentTime, .02);
        for (const source of reply.sources) source.stop(audio.currentTime + .12);
        reply = null;
        followVoice();
    }

    /*
     * ----- The words she is saying -----
     * No vendor tells which word is being said, so it is worked out. A voice spends about the same time on every sound while how many
     * sounds the letters make depends on the language. The pace is set right at each pause, which falls at a comma or at a full stop.
     */
    // Below this loudness a fiftieth of a second is silence. A silence of ten of them is a pause.
    const FRAME = RATE / 50, SILENT_POWER = .015 ** 2, PAUSE_FRAMES = 10;
    // How each language is read: the letters it does not say, those that make one sound together and the sounds said in a second,
    // measured on recorded voices. Its commonest words tell it apart. Any other language is read as the first.
    const PHONETICS = [
        // English
        {
            pace: 14, common: /^(?:the|and|you|is|to|of|for|it|your|with)$/,
            silent: /(?<=[aeiouy][^aeiouhwxy])e(?=s?$)/g,
            oneSound: /ough|augh|eigh|igh|tch|[tscpwg]h|ck|kn|wr|qu|ng|ee|e[aiwy]|o[aiouwy]|a[iuwy]|ie|ue|([bcdfglmnprstz])\1/g
        },
        // Italian
        {
            pace: 16, common: /^(?:il|la|di|che|è|un|per|e|non|le|una|sono)$/,
            silent: /(?<![cgs])h/g,
            oneSound: /[cg]h|gn|gli|sc(?=[ei])|[cg]i(?=[aou])|qu/g
        }
    ];
    // A stop ends a sentence only before a space or a closed quote: the one inside 18:30 does not.
    const SENTENCE_END = /^(?:[.!?…:]+["'»”’)\]]*(?:\s|$)|[。！？])/, COMMA = /^(?:[,;–—](?:\s|$)|[，、；،؛])/;
    const segmenter = new Intl.Segmenter(undefined, { granularity: "word" });

    // Adds up the time spent speaking: a silence counts for half, since the breath between two words belongs to them.
    function weighVoice(spoken, samples) {
        for (const sample of samples) {
            spoken.power += sample * sample;
            if (++spoken.samples < FRAME) continue;
            const isLoud = spoken.power / FRAME > SILENT_POWER, effort = spoken.effort.at(-1) ?? 0;
            spoken.power = spoken.samples = 0;
            spoken.effort.push(effort + (isLoud ? .02 : effort ? .01 : 0));
            if (isLoud) {
                if (spoken.quietFrames >= PAUSE_FRAMES) spoken.pauses.push({ from: effort - spoken.quietFrames * .01, to: effort, seconds: spoken.quietFrames * .02 });
                spoken.quietFrames = 0;
            } else if (effort) spoken.quietFrames++;
        }
    }

    function recognizeLanguage(text) {
        const words = text.toLowerCase().split(/[^\p{L}]+/u);
        const [best] = PHONETICS.map(phonetics => ({ phonetics, hits: words.filter(word => phonetics.common.test(word)).length })).sort((a, b) => b.hits - a.hits);
        return best.phonetics;
    }

    // Digits are said as words: four sounds each, whatever the language. A zero mostly makes its neighbour longer, a currency is a word of its own.
    // Punctuation and emoji are not said.
    function countSounds(segment, { silent, oneSound }) {
        const count = pattern => segment.match(pattern)?.length ?? 0;
        const letters = segment.toLowerCase().replace(/[^\p{L}]/gu, "").replace(silent, "").replace(oneSound, "-").length;
        return letters + 4 * count(/(?!0)\p{N}/gu) + count(/0/g) + 6 * count(/[\p{Sc}%°]/gu);
    }

    // The words of a reply with the sounds made up to each of them and up to each place where she may pause.
    function readText(article) {
        const body = article.querySelector(".message-text"), phonetics = recognizeLanguage(body.textContent);
        const words = [], stops = [], walker = document.createTreeWalker(body, NodeFilter.SHOW_TEXT);
        let sounds = 0, sentence = 0, block = null;
        const endSentence = () => {
            if (stops.at(-1)?.sounds === sounds) stops.pop();
            if (sounds > 0) stops.push({ sounds, isSentence: true });
            sentence = sounds;
        };
        while (walker.nextNode()) {
            const node = walker.currentNode, home = node.parentElement.closest("p, li, tr, h1, h2, h3, h4, h5, h6, pre");
            // Each block is said as a sentence of its own. Code is not said at all.
            if (home !== block) { endSentence(); block = home; }
            if (home?.matches("pre")) continue;
            for (const { segment, index } of segmenter.segment(node.data)) {
                const made = countSounds(segment, phonetics);
                if (made) words.push({ node, start: index, length: segment.length, from: sounds, to: sounds += made, sentence });
                else if (SENTENCE_END.test(node.data.slice(index))) endSentence();
                else if (COMMA.test(node.data.slice(index)) && sounds > sentence) stops.push({ sounds, isSentence: false });
            }
        }
        endSentence();
        return { words, stops, sounds, pace: phonetics.pace, isWhole: !article.matches(".streaming") };
    }

    // How many sounds of the text she has made by now.
    function countSaidSounds(spoken, text) {
        // The sound leaves the loudspeakers a little after it is played, much later through wireless ones.
        const time = audio.currentTime - (audio.outputLatency || 0), piece = spoken.pieces.findLast(({ at }) => at <= time);
        if (!piece) return 0;
        const now = spoken.effort[Math.min(spoken.effort.length - 1, Math.floor((piece.from + Math.min(time - piece.at, piece.seconds)) * 50))] ?? 0;
        const allEffort = (spoken.effort.at(-1) ?? 0) - spoken.quietFrames * .01;

        let effort = 0, sounds = 0;
        for (const [i, stop] of text.stops.entries()) {
            // With all the voice and all the words at hand what is left of one is spread over what is left of the other.
            const pace = spoken.isWhole && text.isWhole && allEffort > effort ? (text.sounds - sounds) / (allEffort - effort) : text.pace;
            const dueAt = place => effort + (place.sounds - sounds) / pace, due = dueAt(stop), next = text.stops[i + 1];
            // The longer the way from the last pause, the further from there the next may fall. She may well not stop at a comma, so there it
            // has to be closer.
            const reach = stop.isSentence ? .5 + (due - effort) * .2 : .3 + (due - effort) * .1;
            // Among the pauses around there a long one ends a sentence more likely than a short one, which may be a comma.
            const [pause] = spoken.pauses.filter(({ from }) => from > effort && Math.abs(from - due) < reach)
                .sort((a, b) => Math.abs(a.from - due) - a.seconds / 2 - Math.abs(b.from - due) + b.seconds / 2);
            // A comma she runs past says nothing about her pace, nor does a pause that belongs to the stop after it.
            if (!stop.isSentence && (!pause || next && Math.abs(pause.from - due) > Math.abs(pause.from - dueAt(next)))) continue;
            const until = pause?.from ?? due;
            if (now < until) return sounds + (stop.sounds - sounds) * Math.max(0, now - effort) / (until - effort);
            sounds = stop.sounds;
            effort = pause?.to ?? until;
            // She is taking her breath.
            if (now < effort) break;
        }
        return sounds;
    }

    let litWord = null;
    function followVoice() {
        tellTheBook();
        const article = reply && isVoiceHeard() && find(`article[data-speech="${reply.id}"]`);
        if (!article) return dimWords();

        // A finished reply is read once, unless the visitor leafed away and back: its words are then new ones.
        if (!reply.text?.isWhole || !reply.text.words[0]?.node.isConnected) reply.text = readText(article);
        // A better guess may fall behind the one before: the light waits there and never goes back.
        const said = reply.readTo = Math.max(reply.readTo, countSaidSounds(reply, reply.text));
        const word = said > 0 && reply.text.words.find(({ to }) => to >= said);
        if (!word) return dimWords();

        const range = document.createRange(), first = reply.text.words.find(({ sentence }) => sentence === word.sentence);
        range.setStart(first.node, first.start);
        range.setEnd(word.node, word.start + Math.ceil(word.length * (said - word.from) / (word.to - word.from)));
        if (window.Highlight) CSS.highlights.set("read-aloud", new Highlight(range));

        // The page follows words and not letters. A word written anew is a new one.
        if (litWord?.node === word.node && litWord.start === word.start) return;
        litWord = word;
        const place = document.createRange();
        place.setStart(word.node, word.start);
        place.setEnd(word.node, word.start + word.length);
        document.dispatchEvent(new CustomEvent("morgana-reads", { detail: place }));
    }

    function dimWords() {
        if (!litWord) return;
        litWord = null;
        if (window.Highlight) CSS.highlights.delete("read-aloud");
        document.dispatchEvent(new CustomEvent("morgana-reads", { detail: null }));
    }

    // How wide the sound of this moment opens her mouth, from 0 to 1.
    function measureVoice() {
        meter.getFloatTimeDomainData(waveform);
        return Math.min(1, Math.sqrt(waveform.reduce((sum, sample) => sum + sample * sample, 0) / waveform.length) * 4.5);
    }

    document.addEventListener("click", event => {
        if (!horn || !event.target.closest(".voice-btn")) return;
        choice = isVoiceOn() ? "off" : "on";
        remember(choice);
        openAudio();
        showHorn();
    });

    // Any touch lets a voice chosen on an earlier visit be heard, so the choice is made once. The horn answers for itself.
    for (const touch of ["pointerdown", "keydown"]) document.addEventListener(touch, event => {
        if (horn && audio?.state === "suspended" && !event.target.closest(".voice-btn")) openAudio();
    }, true);

    // The widget hides its panel without closing the conversation. Nobody expects a voice from a panel they have put away.
    addEventListener("message", event => {
        if (event.source !== parent || !["morgana-opened", "morgana-closed"].includes(event.data)) return;
        isPanelOpen = event.data === "morgana-opened";
        if (horn) openAudio();
    });

    /*
     * ----- Her face -----
     * It is redrawn over the painting from a sheet of itself: eyes in three rows, one a gaze (the visitor, her page, the
     * visitor's) and five steps of the lids a row, then a row of five mouths, from the least open to the widest.
     */
    const face = Object.assign(new Image(), { src: "images/face.webp" });
    const canvas = find("#face"), brush = canvas.getContext("2d");
    // Where the pieces lie, in the painting's own coordinates.
    const EYES = { x: 764, y: 342, w: 130, h: 36 }, MOUTH = { x: 775, y: 387, w: 84, h: 58 }, STEPS = 5;
    // A blink shuts faster than it opens. Milliseconds.
    const LIDS_FALL = 80, LIDS_REST = 50, LIDS_RISE = 150;
    // Without a new letter or a sound for this long she has stopped reading: the typewriter waits for the model between one sentence and
    // the next and a voice takes its breath.
    const SILENCE = 250;
    let lastSoundAt = -Infinity, blinkAt = 2500, hasLooked = false, gaze = 0, lips = 0, shownFace = "";

    function drawFace(now) {
        if (!face.complete || !face.naturalWidth) return;

        // Only a sound moves her lips: lips that moved with the letters would promise a voice that nobody hears.
        const isVoiced = isVoiceHeard() && !hasVoiceFailed, loudness = isVoiced ? measureVoice() : 0;
        if (loudness > .12) lastSoundAt = now;
        const isReading = now - (isVoiced ? lastSoundAt : lastLetterAt) < SILENCE;

        // Whoever reads aloud looks up from the page at every pause.
        if (gaze === 1 && !isReading) blinkAt = Math.min(blinkAt, now);
        const blink = now - blinkAt;
        let lids = 0;
        // The eyes move behind closed lids, so the gaze never jumps in sight. From a glance they always come back to the visitor. It
        // goes often to her page while she reads from it, otherwise now and then to the one that awaits them.
        if (blink > LIDS_FALL && !hasLooked) {
            hasLooked = true;
            gaze = gaze || Math.random() > (isReading ? .5 : .25) ? 0 : isReading ? 1 : 2;
        }
        if (blink > LIDS_FALL + LIDS_REST + LIDS_RISE) {
            // People blink every few seconds, now and then twice in a row. A glance is over sooner.
            blinkAt = now + (gaze ? 900 + Math.random() * 900 : Math.random() < .15 ? 120 : 2200 + Math.random() * 4000);
            hasLooked = false;
        } else if (blink > 0) lids = Math.min(1, blink / LIDS_FALL, (LIDS_FALL + LIDS_REST + LIDS_RISE - blink) / LIDS_RISE);

        // They follow the sound a little behind, as a mouth does: jumping straight to it they would flicker.
        lips += (loudness - lips) * .45;

        const step = Math.round(lids * (STEPS - 1)), opening = Math.round(lips * STEPS);
        const scale = Math.min(devicePixelRatio, 1.5), w = Math.round(canvas.clientWidth * scale), h = Math.round(canvas.clientHeight * scale);
        // Most of the time she only looks at the visitor: a face already on the canvas is not drawn again.
        const nextFace = [w, h, step, gaze, opening].join();
        if (nextFace === shownFace) return;
        shownFace = nextFace;

        if (canvas.width !== w || canvas.height !== h) { canvas.width = w; canvas.height = h; }
        brush.setTransform(w / 1576, 0, 0, h / 768, 0, 0);
        brush.clearRect(0, 0, 1576, 768);
        // At rest the painting itself is her face.
        if (step || gaze) drawPiece(EYES, step, gaze * EYES.h);
        if (opening) drawPiece(MOUTH, opening - 1, 3 * EYES.h);

        function drawPiece(piece, column, top) {
            brush.drawImage(face, column * EYES.w, top, piece.w, piece.h, piece.x, piece.y, piece.w / 2, piece.h / 2);
        }
    }

    let lastDraw = 0;
    function animateFace(now) {
        // Thirty frames a second are plenty for a face and leave the processor to the pages.
        if (now - lastDraw > 32) { lastDraw = now; drawFace(now); }
        if (!calm.matches) requestAnimationFrame(animateFace);
    }
    requestAnimationFrame(animateFace);
})();