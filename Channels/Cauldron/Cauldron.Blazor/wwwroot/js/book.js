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

    // A picture gives its height to the words of its card down to here, in pixels: any smaller it would show nothing. The booklet
    // goes lower, since with many ribbons in the strip its page is hardly taller than a title and a picture.
    const smallestPicture = () => narrow.matches ? 64 : 110;

    // The screenful in view of each paged view. "strayed" tells whether the visitor moved off the line being written or read aloud.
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

    // The word that Morgana is saying, as speech.js tells it; null while she says none.
    let spokenWord = null;

    // While her voice is on it leads her page and the pen does not: she starts reading from the top, where the book must still lie open.
    const isLedByVoice = view => document.body.classList.contains("voiced") && view.matches(".book > .left .paged-view");

    // The screenful holding the word being said, null when there is none. The page is tilted, so places on it are only compared
    // with the page itself and never measured in pixels.
    function screenOfVoice(view) {
        const word = spokenWord?.getBoundingClientRect(), page = view.getBoundingClientRect();
        if (!word?.width) return null;
        const gap = parseFloat(getComputedStyle(view.firstElementChild).columnGap), stride = page.width * (1 + gap / view.clientWidth);
        return Math.round(view.scrollLeft / (view.clientWidth + gap)) + Math.round((word.x + word.width / 2 - page.x - page.width / 2) / stride);
    }

    // The screenful of the form holding the cursor, null when it is elsewhere: nobody writes on a line that is out of sight.
    function screenOfCursor(view) {
        const field = document.activeElement, text = view.firstElementChild;
        if (!field.closest(".reply-form") || !view.contains(field)) return null;
        return Math.round((field.getBoundingClientRect().x - text.getBoundingClientRect().x) / (view.clientWidth + parseFloat(getComputedStyle(text).columnGap)));
    }

    // What a title of a card names. A badge right under it is still part of the title and keeps it no company.
    const contentUnder = title => [...title.nextElementSibling.children].find(block => !block.matches(".rich-card-badge"));

    // The titles of a card whose first content went to the next screenful, leaving them over an empty panel.
    function lonelyTitles(view) {
        const half = view.getBoundingClientRect().width / 2;
        return [...view.querySelectorAll(".rich-card-header, .rich-card-section-header")].filter(title => {
            const content = contentUnder(title);
            return content && content.getClientRects()[0]?.x - title.getClientRects()[0]?.x > half;
        });
    }

    // Splits the sections that are too tall to follow their title whole.
    function splitTallSections(view) {
        for (let title; title = lonelyTitles(view).find(title => contentUnder(title).style.breakInside !== "auto");)
            contentUnder(title).style.breakInside = "auto";
    }

    // Counts the screenfuls once no title stands alone and no words are left at the top of an empty page.
    function settleCards(view) {
        const sections = view.querySelectorAll(".rich-card-section"), keepWhole = blocks => blocks.forEach(block => block.style.breakInside = "");
        const page = view.getBoundingClientRect();
        keepWhole(sections);

        // In the booklet a card that does not fit under the words goes to the next screenful to stay whole. It starts under them all the same
        // when it is too tall for that or when they fill less than half a page, as long as its title has company there.
        for (const card of view.querySelectorAll(".page-card")) {
            card.style.breakInside = "";
            const words = [...card.previousElementSibling?.getClientRects() ?? []].at(-1);
            const isUnderWords = () => card.getClientRects()[0].x - words.x < page.width / 2;
            if (!words || !card.getClientRects().length || isUnderWords()) continue;
            if (card.getClientRects().length === 1 && words.bottom - page.y > page.height / 2) continue;
            card.style.breakInside = "auto";
            const opening = contentUnder(card.querySelector(".rich-card-header"));
            if (opening?.matches(".rich-card-section") && !isUnderWords()) opening.style.breakInside = "auto";
            splitTallSections(view);
            if (lonelyTitles(view).length) keepWhole([card, ...sections]);
        }

        splitTallSections(view);
        return screensOf(view);
    }

    function layOut(paged) {
        const view = paged.querySelector(".paged-view"), text = view.firstElementChild, place = placeOf(view);
        const [up, down] = paged.querySelectorAll(".arrow");
        if (!view.clientWidth) return;

        // The letters shrink by small steps as the text grows, so a reply being written never jumps.
        text.style.fontSize = "";
        up.hidden = down.hidden = true;

        // A table keeps its words whole, unless it would come out of the page. A row tells its width: the table itself may go on in the next screenful.
        for (const table of text.querySelectorAll("table")) {
            table.style.setProperty("--columns", table.rows[0].cells.length);
            table.style.overflowWrap = "";
            if (table.rows[0].offsetWidth > view.clientWidth) table.style.overflowWrap = "anywhere";
        }

        // Pictures start from their smallest, which gives them the best chance to stand with their words. They grow back at the end.
        // On the book Morgana's page holds the card too, undrawn: its frames have no place to compare.
        const frames = [...text.querySelectorAll(".rich-card-image")].filter(frame => frame.getClientRects().length), smallest = smallestPicture();
        if (frames.length) text.style.setProperty("--picture", smallest + "px");

        const size = parseFloat(getComputedStyle(text).fontSize);
        let screens = settleCards(view);
        // In the booklet a card often follows the words, so more than one screenful is the rule and the letters stay as they are.
        for (let scale = .98; !narrow.matches && screens > 1 && scale >= SMALLEST_LETTERS; scale -= .02) {
            text.style.fontSize = size * scale + "px";
            screens = settleCards(view);
        }

        // The arrows take some room of their own, so the screenfuls are counted again with them in place.
        if (screens > 1) {
            up.hidden = down.hidden = false;
            screens = settleCards(view);
        }

        // They grow as far as each stays in its screenful: one that went to the next would leave a hole behind. One still on its way
        // would grow by a height that nobody knows yet, so all wait for it.
        if (frames.length && frames.every(frame => frame.querySelector("img")?.complete ?? true)) {
            const columnsOf = () => frames.map(frame => Math.round(frame.getClientRects()[0].x)).join();
            const columns = columnsOf();
            for (let height = innerHeight / 2; height > smallest; height *= .94) {
                text.style.setProperty("--picture", height + "px");
                if (screensOf(view) === screens && columnsOf() === columns) break;
                text.style.setProperty("--picture", smallest + "px");
            }
        }

        // While a reply is being written the view follows the pen, unless the visitor went back to read.
        const isWriting = !!text.querySelector(".streaming");
        const lead = place.strayed ? place.screen : isLedByVoice(view) ? screenOfVoice(view) ?? place.screen : isWriting ? screens - 1 : screenOfCursor(view) ?? place.screen;
        showScreen(view, Math.max(0, Math.min(lead, screens - 1)));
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
        const lead = isLedByVoice(view) ? screenOfVoice(view) ?? last : screenOfCursor(view) ?? last;
        showScreen(view, screen);
        // Whoever leafs on their own is left alone, until they come back to where the book would lie by itself.
        place.strayed = screen !== lead;
        layOut(paged);
        slideIn(view, way);
    }

    function slideIn(view, way) {
        if (!calm.matches) view.animate([{ transform: `translateY(${way * 26}px)`, opacity: 0 }, {}], { duration: 260, easing: "ease-out" });
    }

    // Morgana turns to the next screenful when her voice gets there.
    document.addEventListener("morgana-reads", event => {
        spokenWord = event.detail;
        const paged = find(".book > .left .paged"), view = paged?.querySelector(".paged-view");
        if (!spokenWord || !view || placeOf(view).strayed) return;
        const screen = placeOf(view).screen;
        if ((screenOfVoice(view) ?? screen) === screen) return;
        layOut(paged);
        slideIn(view, Math.sign(placeOf(view).screen - screen));
    });

    /* ----- Wet ink: the last letters written, painted as a highlight that leaves the text alone ----- */

    const WET_LETTERS = 6;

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

    // The cursor moves through a form by Tab and to every row just added: the sheet goes where it goes.
    document.addEventListener("focusin", event => {
        const paged = event.target.closest(".reply-form")?.closest(".paged"), view = paged?.querySelector(".paged-view");
        if (!view) return;
        const screen = placeOf(view).screen;
        placeOf(view).strayed = false;
        layOut(paged);
        if (placeOf(view).screen !== screen) slideIn(view, Math.sign(placeOf(view).screen - screen));
    });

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
})();