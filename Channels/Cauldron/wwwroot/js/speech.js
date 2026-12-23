"use strict";

/*
 * Morgana as she speaks: her lips, her lids and her gaze.
 *
 * The pages belong to Blazor, so this script watches the letters appear and never edits them. All it writes is the #face canvas,
 * which lies between the painting and the lights that book.js casts over both.
 */
(() => {
    const calm = matchMedia("(prefers-reduced-motion: reduce)");
    const find = selector => document.querySelector(selector);

    /* ----- The letters: her lips move while they come ----- */

    // How much of the reply is on the page and when its last letter came.
    let writtenLetters = 0, lastLetterAt = -Infinity;

    // The class is watched too: a reply that stops streaming brings the count back to none, so the first letter of the next one is heard.
    new MutationObserver(() => {
        const letters = find(".book > .left .streaming .message-text")?.textContent.length ?? 0;
        if (letters > writtenLetters) lastLetterAt = performance.now();
        writtenLetters = letters;
    }).observe(document.body, { subtree: true, childList: true, characterData: true, attributes: true, attributeFilter: ["class"] });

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
    // Without a new letter for this long she has stopped speaking: the typewriter waits for the model between one sentence and the next.
    const SILENCE = 250;
    let blinkAt = 2500, hasLooked = false, gaze = 0, lips = 0, syllable = 0, syllableEnds = 0, isOpenSyllable = false, shownFace = "";

    function drawFace(now) {
        if (!face.complete || !face.naturalWidth) return;
        const isSpeaking = now - lastLetterAt < SILENCE;

        // Whoever reads aloud looks up from the page at every pause.
        if (gaze === 1 && !isSpeaking) blinkAt = Math.min(blinkAt, now);
        const blink = now - blinkAt;
        let lids = 0;
        // The eyes move behind closed lids, so the gaze never jumps in sight. From a glance they always come back to the visitor. It
        // goes often to her page while she reads from it, otherwise now and then to the one that awaits them.
        if (blink > LIDS_FALL && !hasLooked) {
            hasLooked = true;
            gaze = gaze || Math.random() > (isSpeaking ? .5 : .25) ? 0 : isSpeaking ? 1 : 2;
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