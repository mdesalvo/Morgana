"use strict";

/*
 * What only the browser can do with the book: moving through screenfuls, turning the leaf, holding up the card, the sparks.
 *
 * The pages belong to Blazor, which repaints them at every typewriter tick and would break if their nodes were moved or split.
 * So this script watches and never edits: it reads the book from a MutationObserver and writes only what Blazor never renders,
 * which is inline styles, scroll positions, the "hidden" of arrows and card, the content of .stage and the sparks on <body>.
 * No call crosses the circuit, so a slow or a lost connection stops nothing here.
 */
(() => {
    const calm = matchMedia("(prefers-reduced-motion: reduce)");
    const narrow = matchMedia("(max-width: 800px)");
    const find = selector => document.querySelector(selector);

    /* ----- Screenfuls ----- */

    // Letters may shrink this far before the text takes a second screenful: a line too many is not worth one.
    const SMALLEST_LETTERS = .88;

    // The screenful in view of each paged view. "strayed" tells whether the visitor moved off the line being written.
    const places = new WeakMap();

    // Whether the pages are being turned by going up past the first words.
    let turningUp = false;

    const placeOf = view => places.get(view) ?? places.set(view, { screen: 0, strayed: false }).get(view);

    function screensOf(view) {
        const gap = parseFloat(getComputedStyle(view.firstElementChild).columnGap);
        return Math.max(1, Math.round((view.scrollWidth + gap) / (view.clientWidth + gap)));
    }

    function showScreen(view, screen) {
        const gap = parseFloat(getComputedStyle(view.firstElementChild).columnGap);
        const place = placeOf(view), way = Math.sign(screen - place.screen);
        place.screen = screen;
        view.scrollLeft = screen * (view.clientWidth + gap);
        return way;
    }

    function layOut(paged) {
        const view = paged.querySelector(".paged-view"), text = view.firstElementChild, place = placeOf(view);
        const [up, down] = paged.querySelectorAll(".arrow");
        if (!view.clientWidth) return;

        // The letters shrink by small steps as the text grows, so a reply being written never jumps.
        text.style.fontSize = "";
        up.hidden = down.hidden = true;
        const size = parseFloat(getComputedStyle(text).fontSize);
        let screens = screensOf(view);
        // In the booklet a card often follows the words, so more than one screenful is the rule and the letters stay as they are.
        for (let scale = .98; !narrow.matches && screens > 1 && scale >= SMALLEST_LETTERS; scale -= .02) {
            text.style.fontSize = size * scale + "px";
            screens = screensOf(view);
        }

        // The arrows take some room of their own, so the screenfuls are counted again with them in place.
        if (screens > 1) {
            up.hidden = down.hidden = false;
            screens = screensOf(view);
        }

        // While a reply is being written the view follows the pen, unless the visitor went back to read.
        const isWriting = !!text.querySelector(".streaming");
        showScreen(view, isWriting && !place.strayed ? screens - 1 : Math.min(place.screen, screens - 1));
        const turnBack = pageTurner(paged, -1), turnOn = pageTurner(paged, 1);
        if (turnBack || turnOn) up.hidden = down.hidden = false;
        up.disabled = place.screen === 0 && !turnBack;
        down.disabled = place.screen === screens - 1 && !turnOn;
        down.classList.toggle("unread", place.screen < screens - 1);
    }

    // The booklet of a narrow window does not turn sideways, so the same two arrows that move through Morgana's words go on to the
    // exchange before and after them, pressing the margins that are not shown there.
    function pageTurner(paged, way) {
        return narrow.matches && paged.matches(".book > .left > .paged") ? find(`.margin.${way < 0 ? "back" : "forth"}:not([hidden])`) : null;
    }

    // Past the first or the last screenful only an arrow goes on to another exchange: the wheel would change both pages by accident.
    function step(paged, way, isByArrow) {
        const view = paged.querySelector(".paged-view"), place = placeOf(view), last = screensOf(view) - 1;
        const screen = Math.min(last, Math.max(0, place.screen + way));
        if (screen === place.screen) {
            const turner = isByArrow && pageTurner(paged, way);
            if (!turner) return;
            // Going up one arrives at the end of the exchange before, as reading backwards does.
            turningUp = way < 0;
            turner.click();
            return;
        }
        showScreen(view, screen);
        place.strayed = screen < last;
        layOut(paged);
        if (!calm.matches) view.animate([{ transform: `translateY(${way * 26}px)`, opacity: 0 }, {}], { duration: 260, easing: "ease-out" });
    }

    /* ----- Wet ink: the last letters written, painted as a highlight that leaves the text alone ----- */

    const WET_LETTERS = 6;

    // How much of the reply is on the page and when its last letter came: Morgana's lips move with it.
    let writtenLetters = 0, lastLetterAt = -Infinity;

    function wetTheInk() {
        if (!window.Highlight) return;
        const text = find(".book > .left .streaming .message-text");
        CSS.highlights.delete("wet-ink");
        if (!text) return;

        const walker = document.createTreeWalker(text, NodeFilter.SHOW_TEXT), runs = [];
        while (walker.nextNode()) if (walker.currentNode.data.trim()) runs.push(walker.currentNode);
        const ranges = [];
        for (let left = WET_LETTERS; left > 0 && runs.length;) {
            const run = runs.pop(), end = run.data.trimEnd().length, range = document.createRange();
            range.setStart(run, Math.max(0, end - left));
            range.setEnd(run, end);
            ranges.push(range);
            left -= end;
        }
        CSS.highlights.set("wet-ink", new Highlight(...ranges));
    }

    function hearTheLetters() {
        const letters = find(".book > .left .streaming .message-text")?.textContent.length ?? 0;
        if (letters > writtenLetters) lastLetterAt = performance.now();
        writtenLetters = letters;
    }

    /* ----- The card ----- */

    const knownSheets = new WeakSet();

    function holdUp(sheet) {
        sheet.hidden = false;
        layOut(sheet.querySelector(".paged"));
        if (!calm.matches) sheet.animate(
            [{ transform: `translate(${sheet.matches(".reply-sheet") ? "-62%" : "62%"}, 48%) scale(.05)`, opacity: 0, filter: "blur(14px) brightness(3)" },
             { opacity: 1, filter: "blur(3px) brightness(1.6)", offset: .6 }, {}],
            { duration: 900, easing: "cubic-bezier(.2, .8, .3, 1)" });
    }

    function tendTheSheet() {
        const sheet = find(".sheet:not(.reply-sheet)");
        for (const newSheet of document.querySelectorAll(".sheet")) {
            if (knownSheets.has(newSheet)) continue;
            knownSheets.add(newSheet);
            // In the booklet the card is part of the page and only the visitor's form hangs over it.
            if (!narrow.matches || newSheet !== sheet) holdUp(newSheet);
        }
        document.querySelectorAll(".recall").forEach(recall => recall.setAttribute("aria-expanded", String(!!sheet && !sheet.hidden)));
    }

    /* ----- The turning leaf ----- */

    // The pages as they were before Blazor changed them: once the change is seen they are gone.
    let before = null, typed = "", turning = 0;

    function copyPages() {
        const copy = side => {
            const page = find(`.book > .${side}`), twin = page.cloneNode(true);
            const shownAt = [...page.querySelectorAll(".paged-view")].map(view => view.scrollLeft);
            const hand = twin.querySelector("textarea");
            if (hand) hand.value = typed;
            // A copy keeps its place in the text only once it is in the document.
            return { twin, settle: () => twin.querySelectorAll(".paged-view").forEach((view, i) => { view.scrollLeft = shownAt[i]; }) };
        };
        return { index: +find(".book").dataset.spread, left: copy("left"), right: copy("right") };
    }

    async function turnLeaf(index) {
        const stage = find(".stage"), mine = ++turning, forward = index > before.index;
        const left = find(".book > .left"), right = find(".book > .right");
        stage.replaceChildren();
        left.style.visibility = right.style.visibility = "";
        if (calm.matches || narrow.matches) return;

        // Going on, the leaf carries the old right page away and lays the new left one over the old; going back, the opposite.
        const after = copyPages(), leaf = document.createElement("div");
        leaf.className = "leaf";
        leaf.append(...(forward ? [before.right.twin, after.left.twin] : [after.right.twin, before.left.twin]));
        const under = forward ? before.left : before.right, waiting = forward ? left : right;
        waiting.style.visibility = "hidden";
        stage.append(under.twin, leaf);
        for (const page of [before.left, before.right, after.left, after.right]) page.settle();

        const path = [{ transform: "rotateY(0)" }, { transform: "rotateY(-180deg)" }];
        await leaf.animate(forward ? path : path.reverse(), { duration: 850, easing: "cubic-bezier(.45, .05, .35, 1)", fill: "forwards" }).finished;

        // A later turn has already taken the stage.
        if (mine !== turning) return;
        stage.replaceChildren();
        waiting.style.visibility = "";
    }

    // What the visitor said leaves as sparks that climb to the book in Morgana's hands.
    function release() {
        if (calm.matches) return;
        const from = find(".book > .right").getBoundingClientRect();
        for (let i = 0; i < 26; i++) {
            const mote = document.createElement("i"), x = from.left + from.width * (.1 + Math.random() * .7), y = from.top + 30 + Math.random() * 110;
            mote.className = "mote";
            mote.style.left = x + "px";
            mote.style.top = y + "px";
            document.body.append(mote);
            mote.animate(
                [{ transform: "none", opacity: 0 }, { opacity: 1, offset: .2 },
                 { transform: `translate(${innerWidth / 2 - x}px, ${innerHeight * .6 - y}px) scale(.2)`, opacity: 0 }],
                { duration: 900 + Math.random() * 700, delay: Math.random() * 250, easing: "ease-in", fill: "both" }).finished.then(() => mote.remove());
        }
    }

    /* ----- Every repaint of Blazor's passes here, before the browser paints it ----- */

    // Below zero until the conversation is on screen: what comes after the glow turns no leaf.
    let shownIndex = -1, hand = null;

    function follow() {
        const book = find(".book");
        if (!book) return;

        const index = +book.dataset.spread, hasTurned = shownIndex >= 0 && index !== shownIndex;
        shownIndex = index;

        // New pages are read from their top, from their end when one came up to them.
        if (hasTurned) {
            const view = find(".book > .left .paged-view");
            places.set(view, { screen: turningUp ? Infinity : 0, strayed: false });
            turningUp = false;
            if (narrow.matches && !calm.matches) view.animate([{ transform: `translateY(${index > before?.index ? 26 : -26}px)`, opacity: 0 }, {}], { duration: 260, easing: "ease-out" });
        }

        tendTheSheet();
        document.querySelectorAll(".book > .page .paged, .sheet:not([hidden]) .paged").forEach(layOut);

        if (hasTurned && before) {
            const isSending = index > before.index && find(".study").classList.contains("waiting");
            turnLeaf(index);
            if (isSending) release();
        }
        wetTheInk();
        hearTheLetters();

        // The visitor's turn to write: the pen is in their hand. On a touch screen it would only raise the keyboard over the book.
        const textarea = find(".book > .right textarea");
        if (textarea && textarea !== hand && !matchMedia("(pointer: coarse)").matches && document.activeElement === document.body)
            textarea.focus({ preventScroll: true });
        if (textarea !== hand) typed = textarea?.value ?? "";
        hand = textarea;

        // Pages being written change many times a second and nobody turns them by hand in that instant.
        if (!find(".streaming")) before = copyPages();
    }

    new MutationObserver(records => {
        // The copies of a turning leaf and the sparks are this script's own doing.
        if (records.some(({ target }) => target !== document.body && !target.closest?.(".stage"))) follow();
    }).observe(document.body, { subtree: true, childList: true, characterData: true, attributes: true, attributeFilter: ["data-spread", "class"] });

    // The glow stays until the paintings are there, so the room and the book appear whole. A painting that fails holds nobody back.
    const paintings = ["images/room.webp", narrow.matches ? "images/booklet.webp" : "images/book.webp"].map(source => Object.assign(new Image(), { src: source }).decode());
    Promise.allSettled(paintings).then(() => { document.body.classList.add("painted"); follow(); });

    addEventListener("resize", follow);
    // A picture arrives after its card was laid out and pushes the rest down: the screenfuls are counted again.
    for (const outcome of ["load", "error"]) document.addEventListener(outcome, event => { if (event.target.matches?.(".sheet img, .book img")) follow(); }, true);
    // Late fonts change how much fits a page.
    document.fonts.ready.then(follow);

    /* ----- The visitor's gestures ----- */

    document.addEventListener("click", event => {
        const arrow = event.target.closest(".arrow"), sheet = find(".sheet:not(.reply-sheet)");
        if (arrow) step(arrow.closest(".paged"), arrow.classList.contains("up") ? -1 : 1, true);
        else if (event.target.closest(".recall") && sheet) { if (sheet.hidden) holdUp(sheet); else sheet.hidden = true; tendTheSheet(); }
        else if (event.target.closest(".sheet-close")) { event.target.closest(".sheet").hidden = true; tendTheSheet(); }
    });

    let lastStep = 0;
    document.addEventListener("wheel", event => {
        // Seen through the widget, a wheel the book let go would scroll the page that hosts it. Only words too long for their
        // line still need the browser to scroll them. With Ctrl the wheel is a zoom and stays the visitor's.
        const words = event.target.closest?.("textarea");
        if (window !== top && !event.ctrlKey && !(words?.scrollHeight > words?.clientHeight)) event.preventDefault();

        // Each page answers for the whole of its own paper, margins and question included. The other one stays still.
        const paged = event.target.closest?.(".paged") ?? event.target.closest?.(".page")?.querySelector(".paged");
        // One notch, one screenful: a touchpad sends dozens of events for a single gesture.
        if (!paged || Math.abs(event.deltaY) < 8 || event.timeStamp - lastStep < 350) return;
        lastStep = event.timeStamp;
        step(paged, Math.sign(event.deltaY), false);
    }, { passive: false });

    document.addEventListener("input", event => { if (event.target === hand) typed = hand.value; });

    // The browser's own notice would be a stranger's voice in the room: the cursor on the field to put right says enough.
    document.addEventListener("invalid", event => {
        event.preventDefault();
        // Several fields can hold the same form back: the cursor goes to the first.
        if (event.target.form?.querySelector("input:invalid, select:invalid") === event.target) event.target.focus();
    }, true);

    document.addEventListener("keydown", event => {
        // The form lies over everything else, so it is the first to go.
        const sheet = find(".reply-sheet") ?? find(".sheet:not([hidden])");
        // Enter sends: the line break it would leave in the text is never wanted.
        if (event.key === "Enter" && !event.shiftKey && !event.isComposing && event.target.matches?.("textarea")) event.preventDefault();
        if (event.key === "Escape") sheet?.querySelector(".sheet-close").click();
        // Words typed with the focus nowhere are meant for the line the quill lies on.
        if (event.target === document.body && event.key.length === 1 && !event.ctrlKey && !event.metaKey && !event.altKey)
            find(".book > .right textarea:enabled")?.focus({ preventScroll: true });
        // The arrow keys turn the pages, unless they are moving through words being written.
        if (event.target.value || event.target.matches?.(".field *")) return;
        if (event.key === "ArrowLeft") find(".margin.back:not([hidden])")?.click();
        if (event.key === "ArrowRight") find(".margin.forth:not([hidden])")?.click();
    });

    /* ----- What lives in the room: sparks on Morgana's two plumes, bubbles in the cauldron, flames, a star, her face, the trails. Coordinates are the painting's ----- */

    const PLUMES = [[[797, 585], [690, 400], [520, 420], [345, 130]], [[797, 585], [900, 400], [1080, 420], [1250, 130]]];
    const FLAMES = [[403, 432, 1], [415, 463, .7], [435, 455, .7], [1181, 383, .6], [1210, 380, .6], [1233, 375, .6], [1305, 508, 1.2], [1261, 615, 1]];
    // Two of the stars painted in the window. The first twinkles over the book. The booklet has its state line right there, so it
    // takes the second, on the other side of the hat.
    const STARS = { book: [906, 152.5], booklet: [712.5, 172.5] };
    const TWINKLE_SECONDS = 3;
    const sparks = Array.from({ length: 90 }, (_, i) => ({ plume: i % 2, at: Math.random(), pace: .03 + Math.random() * .05, drift: (Math.random() - .5) * 2, size: .8 + Math.random() * 2, beat: Math.random() * 7 }));
    const bubbles = Array.from({ length: 26 }, () => ({ at: Math.random(), pace: .12 + Math.random() * .2, x: (Math.random() - .5) * 2, size: 2 + Math.random() * 6 }));
    const canvas = find("#magic"), brush = canvas.getContext("2d");

    function halo(x, y, radius, rgb, alpha) {
        const light = brush.createRadialGradient(x, y, 0, x, y, radius);
        light.addColorStop(0, `rgba(${rgb},${Math.max(0, alpha)})`);
        light.addColorStop(1, `rgba(${rgb},0)`);
        brush.fillStyle = light;
        brush.fillRect(x - radius, y - radius, 2 * radius, 2 * radius);
    }

    /*
     * Her face is redrawn over the painting from a sheet of itself: eyes in three rows, one a gaze (the visitor, her page, the
     * visitor's) and five steps of the lids a row, then a row of five mouths, from the least open to the widest.
     */
    const face = Object.assign(new Image(), { src: "images/face.webp" });
    const EYES = { x: 764, y: 342, w: 130, h: 36 }, MOUTH = { x: 775, y: 387, w: 84, h: 58 }, STEPS = 5;
    // A blink shuts faster than it opens. Milliseconds.
    const LIDS_FALL = 80, LIDS_REST = 50, LIDS_RISE = 150;
    // Without a new letter for this long she has stopped speaking: the typewriter waits for the model between one sentence and the next.
    const SILENCE = 250;
    let blinkAt = 2500, hasLooked = false, gaze = 0, lips = 0, syllable = 0, syllableEnds = 0, isOpenSyllable = false;

    function drawFace(now) {
        if (!face.complete || !face.naturalWidth) return;
        const isSpeaking = now - lastLetterAt < SILENCE;

        const blink = now - blinkAt;
        let lids = 0;
        // The eyes move behind closed lids, so the gaze never jumps in sight. From a glance they always come back to the visitor: it
        // goes to the page she is writing, otherwise to the one that awaits them.
        if (blink > LIDS_FALL && !hasLooked) {
            hasLooked = true;
            gaze = gaze || Math.random() < .75 ? 0 : isSpeaking ? 1 : 2;
        }
        if (blink > LIDS_FALL + LIDS_REST + LIDS_RISE) {
            // People blink every few seconds, now and then twice in a row. A glance is over sooner.
            blinkAt = now + (gaze ? 900 + Math.random() * 900 : Math.random() < .15 ? 120 : 2200 + Math.random() * 4000);
            hasLooked = false;
        } else if (blink > 0) lids = Math.min(1, blink / LIDS_FALL, (LIDS_FALL + LIDS_REST + LIDS_RISE - blink) / LIDS_RISE);

        // Open and nearly closed syllables alternate, none as wide or as long as the one before.
        if (isSpeaking && now > syllableEnds) {
            isOpenSyllable = !isOpenSyllable;
            syllable = isOpenSyllable ? .4 + Math.random() * .6 : Math.random() * .25;
            syllableEnds = now + 80 + Math.random() * 90;
        }
        lips += ((isSpeaking ? syllable : 0) - lips) * .45;

        const step = Math.round(lids * (STEPS - 1)), opening = Math.round(lips * STEPS);
        // At rest the painting itself is her face.
        if (step || gaze) drawPiece(EYES, step, gaze * EYES.h);
        if (opening) drawPiece(MOUTH, opening - 1, 3 * EYES.h);

        function drawPiece(piece, column, top) {
            brush.drawImage(face, column * EYES.w, top, piece.w, piece.h, piece.x, piece.y, piece.w / 2, piece.h / 2);
        }
    }

    function drawMagic(now) {
        const scale = Math.min(devicePixelRatio, 1.5), w = Math.round(canvas.clientWidth * scale), h = Math.round(canvas.clientHeight * scale);
        if (canvas.width !== w || canvas.height !== h) { canvas.width = w; canvas.height = h; }
        const study = find(".study")?.classList, t = now / 1000;
        // The magic hurries while an answer is awaited and takes the colour of whoever speaks.
        const haste = study?.contains("waiting") ? 3 : 1, glow = study?.contains("agent") ? "255,150,205" : "205,170,255";
        brush.setTransform(w / 1576, 0, 0, h / 768, 0, 0);
        brush.clearRect(0, 0, 1576, 768);
        // Her face covers the painting, then every light adds to both.
        brush.globalCompositeOperation = "source-over";
        drawFace(now);
        brush.globalCompositeOperation = "lighter";

        halo(797, 560, 170, glow, (.13 + .06 * Math.sin(t * 1.4)) * (haste > 1 ? 2 : 1));
        for (const [i, [x, y, r]] of FLAMES.entries()) halo(x + Math.sin(t * 7 + i) * .6, y, 46 * r, "255,170,80", .17 + .07 * Math.sin(t * 9 + i * 2) * Math.sin(t * 3.1 + i));

        // Cubed, the light is a brief flash between long darks, as a star twinkles. Two thin rays cross on the point itself.
        const starlight = Math.max(0, Math.sin(2 * Math.PI * t / TWINKLE_SECONDS)) ** 3, [starX, starY] = narrow.matches ? STARS.booklet : STARS.book;
        halo(starX, starY, 7, "215,230,255", starlight * .9);
        brush.fillStyle = `rgba(230,240,255,${starlight * .6})`;
        brush.fillRect(starX - 6, starY - .3, 12, .6);
        brush.fillRect(starX - .3, starY - 6, .6, 12);

        for (const spark of sparks) {
            spark.at += spark.pace * haste / 30;
            if (spark.at > 1) { spark.at = 0; spark.drift = (Math.random() - .5) * 2; }
            const u = spark.at, v = 1 - u, [a, b, c, d] = PLUMES[spark.plume], spread = 14 + 46 * u;
            const on = axis => v ** 3 * a[axis] + 3 * v * v * u * b[axis] + 3 * v * u * u * c[axis] + u ** 3 * d[axis];
            const x = on(0) + spark.drift * spread, y = on(1) + Math.sin(t + spark.beat) * 8 + spark.drift * spread * .4;
            const light = Math.max(0, Math.sin(Math.PI * u) * (.55 + .45 * Math.sin(t * 4 + spark.beat)));
            halo(x, y, spark.size * 4, glow, light * .55);
            brush.fillStyle = `rgba(255,250,255,${light})`;
            brush.beginPath();
            brush.arc(x, y, spark.size * .6, 0, 7);
            brush.fill();
        }

        for (const bubble of bubbles) {
            bubble.at += bubble.pace / 30;
            if (bubble.at > 1) { bubble.at = 0; bubble.x = (Math.random() - .5) * 2; }
            const x = 298 + bubble.x * (46 + 18 * bubble.at) + Math.sin(t * 2 + bubble.size) * 4, y = 568 - bubble.at * 150;
            brush.strokeStyle = `rgba(120,215,255,${.6 * Math.max(0, Math.sin(Math.PI * bubble.at))})`;
            brush.lineWidth = 1;
            brush.beginPath();
            brush.arc(x, y, bubble.size * (.5 + bubble.at * .5), 0, 7);
            brush.stroke();
        }
    }

    /*
     * The trails waver. Where they lie the painting is drawn again by the graphics card, pulled by slow waves that climb with them
     * and open outwards from the book: the mask fades to nothing at their rims, where the copy meets the painting unmoved.
     * Without WebGL 2 the canvas stays empty and the trails stay still.
     */
    const wavering = find("#trail").getContext("webgl2");
    let waver = null;
    if (wavering) Promise.all(["images/room.webp", "images/trail.webp"].map(source => {
        const picture = new Image();
        picture.src = source;
        return picture.decode().then(() => picture);
    })).then(([room, trails]) => { waver = makeWaver(room, trails); }).catch(() => {});

    function makeWaver(room, trails) {
        const gl = wavering, program = gl.createProgram();
        const shaders = [[gl.VERTEX_SHADER, `#version 300 es
            void main() { gl_Position = vec4(vec2(gl_VertexID & 1, gl_VertexID >> 1) * 4.0 - 1.0, 0.0, 1.0); }`],
        [gl.FRAGMENT_SHADER, `#version 300 es
            precision highp float;
            uniform sampler2D room, trails;
            uniform float t;
            uniform vec2 size;
            out vec4 color;
            void main() {
                vec2 uv = vec2(gl_FragCoord.x / size.x, 1.0 - gl_FragCoord.y / size.y), p = uv * vec2(1576.0, 768.0);
                float m = texture(trails, uv).r, away = abs(p.x - 797.0);
                if (m < 0.004) { color = vec4(0.0); return; }
                vec2 pull = m * vec2(4.0 * sin(p.y / 48.0 + t * 1.25) + 1.5 * sin(p.y / 21.0 + away / 37.0 + t * 2.1),
                                     3.0 * sin(away / 52.0 - t * 1.05) + sin(away / 19.0 - t * 1.7));
                float a = smoothstep(0.004, 0.12, m);
                color = vec4(texture(room, (p - pull) / vec2(1576.0, 768.0)).rgb * a, a);
            }`]];
        for (const [kind, source] of shaders) {
            const shader = gl.createShader(kind);
            gl.shaderSource(shader, source);
            gl.compileShader(shader);
            gl.attachShader(program, shader);
        }
        gl.linkProgram(program);
        if (!gl.getProgramParameter(program, gl.LINK_STATUS)) return null;
        gl.useProgram(program);
        for (const [unit, picture, name] of [[0, room, "room"], [1, trails, "trails"]]) {
            gl.activeTexture(gl.TEXTURE0 + unit);
            gl.bindTexture(gl.TEXTURE_2D, gl.createTexture());
            gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, picture);
            // The room is drawn at a fraction of its size: without the smaller copies the waving trails would shimmer.
            gl.generateMipmap(gl.TEXTURE_2D);
            gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR);
            gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
            gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
            gl.uniform1i(gl.getUniformLocation(program, name), unit);
        }
        return { time: gl.getUniformLocation(program, "t"), size: gl.getUniformLocation(program, "size") };
    }

    function drawTrails(t) {
        const gl = wavering;
        if (!waver || gl.isContextLost()) return;
        const scale = Math.min(devicePixelRatio, 2), w = Math.round(gl.canvas.clientWidth * scale), h = Math.round(gl.canvas.clientHeight * scale);
        if (gl.canvas.width !== w || gl.canvas.height !== h) { gl.canvas.width = w; gl.canvas.height = h; }
        gl.viewport(0, 0, w, h);
        gl.uniform1f(waver.time, t);
        gl.uniform2f(waver.size, w, h);
        gl.drawArrays(gl.TRIANGLES, 0, 3);
    }

    let lastDraw = 0;
    function animateMagic(now) {
        // Thirty frames a second are plenty for candlelight and leave the processor to the pages.
        if (now - lastDraw > 32) { lastDraw = now; drawTrails(now / 1000); drawMagic(now); }
        if (!calm.matches) requestAnimationFrame(animateMagic);
    }
    requestAnimationFrame(animateMagic);
})();