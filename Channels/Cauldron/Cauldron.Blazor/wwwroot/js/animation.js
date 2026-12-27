"use strict";

/*
 * What moves in the painted room: Morgana herself, her trails of light, the sparks, the cauldron, the candles and a star.
 *
 * The pages belong to Blazor, so this script watches them and never edits them: it reads who speaks, whether an answer is awaited, the
 * letters as they come and the visitor's own writing. All it writes is two canvases laid over the painting: #morgana, which draws
 * the painting again where it moves, then #magic with the lights that fall over it.
 * How her voice sounds comes from speech.js, which hands over the function that measures it.
 * Coordinates are the painting's everywhere, 1576 by 768.
 */
(() => {
    const calm = matchMedia("(prefers-reduced-motion: reduce)");
    const narrow = matchMedia("(max-width: 800px)");
    const find = selector => document.querySelector(selector);

    /* ----- What goes on around her ----- */

    // How much of the reply is on the page and when its last letter came.
    let writtenLetters = 0, lastLetterAt = -Infinity;
    // When the visitor last wrote, last gave any sign of being there and first saw the book.
    let lastInputAt = -Infinity, lastSignAt = 0, bookOpenedAt = Infinity;
    // Tells how loud and how bright her voice is right now, null while nobody hears one.
    let measureVoice = () => null;

    // The class is watched too: a reply that stops streaming brings the count back to none, so the first letter of the next one is seen.
    new MutationObserver(() => {
        const letters = find(".book > .left .streaming .message-text")?.textContent.length ?? 0;
        if (letters > writtenLetters) lastLetterAt = performance.now();
        writtenLetters = letters;
        if (bookOpenedAt === Infinity && find(".study.ready")) bookOpenedAt = performance.now();
    }).observe(document.body, { subtree: true, childList: true, characterData: true, attributes: true, attributeFilter: ["class"] });

    document.addEventListener("morgana-voice", event => { measureVoice = event.detail; });
    document.addEventListener("input", () => { lastInputAt = performance.now(); });
    for (const sign of ["pointermove", "pointerdown", "keydown", "wheel"]) addEventListener(sign, () => {
        const now = performance.now();
        // Left alone she has gone back to her book: whoever comes back is looked at.
        if (now - lastSignAt > ALONE_AFTER) blinkAt = Math.min(blinkAt, now);
        lastSignAt = now;
    }, { passive: true });

    /*
     * ----- Her body -----
     * Every value below is a distance on the painting, an angle or a share from 0 to 1. The springs carry each from where it is to where it
     * should be, so she starts gently, arrives without stopping dead and never jumps.
     */
    const VISITOR = 0, HER_PAGE = 1, VISITOR_PAGE = 2;
    // A blink shuts faster than it opens. Milliseconds.
    const LIDS_FALL = 80, LIDS_REST = 50, LIDS_RISE = 150, BLINK = LIDS_FALL + LIDS_REST + LIDS_RISE;
    // Without a new letter or a sound for this long she has stopped reading: the typewriter waits for the model between one sentence and
    // the next and a voice takes its breath.
    const SILENCE = 250;
    // A silence this long is no longer a breath between two sentences.
    const SPEECH_OVER = 1500;
    // The visitor is still writing between one word and the next. With no sign of them for ALONE_AFTER she reads on her own.
    const WRITING_LASTS = 1500, ALONE_AFTER = 20000, WELCOME_LASTS = 7000;
    // Steps of the lids and of the mouth in the sheet of face.webp.
    const STEPS = 5;

    const springs = {};
    let blinkAt = 2500, hasLooked = false, hasNews = false, gaze = VISITOR, scene = "", lastChangeAt = 0;
    let lastSoundAt = -Infinity, lips = 0, usualLoudness = 0, brightness = .5, breath = 0, isInhaling = true;

    // Damping 1 arrives and stays, less than that swings past and comes back, as hair does.
    function pull(name, target, stiffness, seconds, damping = 1) {
        const spring = springs[name] ??= { at: target, speed: 0 }, steps = Math.ceil(seconds * 60), step = seconds / steps;
        for (let i = 0; i < steps; i++) {
            spring.speed += (stiffness ** 2 * (target - spring.at) - 2 * damping * stiffness * spring.speed) * step;
            spring.at += spring.speed * step;
        }
        return spring.at;
    }

    // Every glance has its reason. From most of them she comes back to the visitor now and then.
    function chooseGaze(now, isReading, isWaiting, isWriting) {
        const chance = Math.random();
        if (isReading) return gaze || chance > .5 ? VISITOR : HER_PAGE;
        if (isWaiting) return gaze === HER_PAGE && chance < .2 ? VISITOR : HER_PAGE;
        if (isWriting) return gaze === VISITOR_PAGE && chance < .3 ? VISITOR : VISITOR_PAGE;
        if (now - lastSignAt > ALONE_AFTER) return gaze === HER_PAGE && chance < .15 ? VISITOR : HER_PAGE;
        return gaze || chance > .12 ? VISITOR : VISITOR_PAGE;
    }

    function moveMorgana(now, seconds, isWaiting) {
        const t = now / 1000, voice = measureVoice(), loudness = voice?.loudness ?? 0;
        if (loudness > .12) lastSoundAt = now;
        const isSpeaking = !!voice && now - lastSoundAt < SILENCE, isWriting = now - lastInputAt < WRITING_LASTS;
        // With a voice she reads as long as it sounds and not as long as the letters come.
        const isReading = voice ? isSpeaking : now - lastLetterAt < SILENCE;

        // What changes around her is looked at right away. Caught with her lids already down, she looks at the next blink, which comes at once.
        const nextScene = [isReading, isWaiting, isWriting].join();
        if (nextScene !== scene) { scene = nextScene; hasNews = true; lastChangeAt = now; blinkAt = Math.min(blinkAt, now + 120); }

        const blink = now - blinkAt;
        let lids = 0;
        // The eyes move behind closed lids, so the gaze never jumps in sight.
        if (blink > LIDS_FALL && !hasLooked) {
            const nextGaze = chooseGaze(now, isReading, isWaiting, isWriting);
            hasLooked = true;
            hasNews = false;
            if (nextGaze !== gaze) { gaze = nextGaze; lastChangeAt = now; }
        }
        if (blink > BLINK) {
            // People blink every few seconds, now and then twice in a row. A glance is over sooner, unless something holds it.
            blinkAt = now + (hasNews ? 120 : gaze && !isReading ? 1800 + Math.random() * 2600 : gaze ? 900 + Math.random() * 900 : Math.random() < .15 ? 120 : 2200 + Math.random() * 4000);
            hasLooked = false;
        } else if (blink > 0) lids = Math.min(1, blink / LIDS_FALL, (BLINK - blink) / LIDS_RISE);

        // Only a sound moves her lips: lips that moved with the letters would promise a voice that nobody hears. They follow it a little
        // behind, as a mouth does: jumping straight to it they would flicker. The delay is the same at any number of frames a second.
        const follow = pace => 1 - Math.exp(-pace * seconds);
        lips += (loudness - lips) * follow(18);
        usualLoudness += (loudness - usualLoudness) * follow(1.9);
        if (loudness > .12) brightness += (voice.brightness - brightness) * follow(11);
        // What stands out of the usual loudness is the syllable she leans on.
        const accent = isSpeaking ? Math.max(0, loudness - usualLoudness) : 0;

        // Speaking spends her breath and a pause takes it again, quickly. Silent, it comes and goes on its own.
        if (isSpeaking) { breath -= seconds * .22; isInhaling = false; }
        else if (now - lastSoundAt < SPEECH_OVER) breath += seconds * 2.2;
        else {
            if (breath > .97) isInhaling = false; else if (breath < .06) isInhaling = true;
            breath += seconds * (isInhaling ? .62 : -.4 * (.25 + breath));
        }
        breath = Math.max(0, Math.min(1, breath));

        // Her head goes where she looks. It is never quite still either: slow waves that never meet again the same way.
        const side = [0, -1, 1][gaze], drift = Math.sin(t * .43) + .6 * Math.sin(t * .71 + 1.3), roll = Math.sin(t * .31 + 2) + .5 * Math.sin(t * .83);
        const x = pull("x", side * 2.4 + drift * .9, 3.2, seconds), tilt = pull("tilt", side * .01 + roll * .0045 + (isWriting ? .006 : 0), 2.6, seconds);
        // Hair and hat come after her head, late and a little too far.
        const swing = x + tilt * 200;

        return {
            head: [x, pull("y", (gaze ? 2 : 0) + accent * 3.2 + (isWaiting ? .5 : 0), 7, seconds, .8), tilt, pull("turn", side * 2.6 + drift * .5, 4, seconds)],
            chest: [pull("rise", breath, 5, seconds) * 2.6, pull("nod", (gaze ? 1.8 : 0) + accent * 3, 8, seconds, .8),
                (pull("hair", swing, 3.4, seconds, .35) - swing) * 1.6 + Math.sin(t * .9) * .5, (pull("tip", swing, 4.2, seconds, .25) - swing) * 1.8],
            // Brows up to listen and down to search. She smiles at whoever arrives. Lips go wide on bright sounds and round on dark ones.
            mood: [pull("brows", isWriting ? 1.5 : isWaiting ? -.7 : accent * 2.2, 6, seconds),
                pull("smile", now - bookOpenedAt < WELCOME_LASTS && now > bookOpenedAt ? 1.7 : isWaiting || isSpeaking ? 0 : .35, 2.4, seconds),
                pull("width", isSpeaking ? (brightness - .5) * .5 : 0, 14, seconds),
                pull("glow", .16 + .12 * Math.sin(t * 1.4) + (isWaiting ? .3 + .18 * Math.sin(t * 3.4) : 0) + lips * .7, 9, seconds)],
            pieces: [Math.round(lids * (STEPS - 1)), gaze, Math.round(lips * STEPS), .28 + .2 * Math.sin(t * 9) * Math.sin(t * 3.1) + .1 * Math.sin(t * 14.3)],
            // Nothing is happening and her last gesture is over.
            isQuiet: !isReading && !isWaiting && !isWriting && blink <= 0 && now - lastChangeAt > 1500
        };
    }

    /*
     * ----- Her painting -----
     * One canvas and one draw of the graphics card: the painting drawn again, pulled by a few units where motion.webp allows it. Its three
     * channels are soft masks: the trails, her head and what rises with her breath. They fade to nothing at their rims, where the copy
     * meets the painting unmoved. Behind her head lies window.webp, the window she hides with her outline as its transparency, so the frames
     * stay straight while she moves. Eyes and mouth come from the sheet of face.webp: eyes in three rows, one a gaze and five steps of
     * the lids a row, then a row of five mouths, from the least open to the widest.
     * Without WebGL 2 the canvas stays empty and the painting stays still.
     */
    const VERTEX = `#version 300 es
        void main() { gl_Position = vec4(vec2(gl_VertexID & 1, gl_VertexID >> 1) * 4.0 - 1.0, 0.0, 1.0); }`;
    const FRAGMENT = `#version 300 es
        precision highp float;
        uniform sampler2D room, motion, face, window;
        uniform vec2 size;
        uniform float t;
        uniform vec4 head;    // sideways, down, tilt, how far it has turned
        uniform vec4 chest;   // rise, nod, sway of the hair, sway of the hat's tip
        uniform vec4 mood;    // brows, smile, width of the lips, glow of the book
        uniform vec4 pieces;  // step of the lids, gaze, step of the mouth, flicker of the candles
        uniform float reach;  // how much wider her gestures are than at full size
        uniform vec3 tint;    // the light of whoever speaks
        out vec4 color;
        const vec2 ROOM = vec2(1576.0, 768.0), SHEET = vec2(650.0, 166.0);
        const vec4 WINDOW = vec4(620.0, 150.0, 340.0, 320.0);

        float bump(vec2 p, vec2 at, vec2 reach) { vec2 d = (p - at) / reach; return exp(-dot(d, d)); }

        // A piece of the sheet over the painting, where p falls inside of it.
        vec3 lay(vec3 under, vec2 p, vec4 box, vec2 corner) {
            vec2 q = p - box.xy;
            if (any(lessThan(q, vec2(0.5))) || any(greaterThan(q, box.zw - 0.5))) return under;
            vec4 piece = textureLod(face, (corner + q * 2.0) / SHEET, 0.0);
            return mix(under, piece.rgb, piece.a);
        }

        void main() {
            vec2 uv = vec2(gl_FragCoord.x / size.x, 1.0 - gl_FragCoord.y / size.y), p = uv * ROOM;
            vec3 m = texture(motion, uv).rgb;
            float most = max(m.r, max(m.g, m.b));
            if (most < 0.004) { color = vec4(0.0); return; }

            // The trails waver in slow waves that climb with them and open outwards from the book.
            float away = abs(p.x - 797.0), outwards = sign(p.x - 797.0);
            vec2 waves = m.r * vec2(4.0 * sin(p.y / 48.0 + t * 1.25) + 1.5 * sin(p.y / 21.0 + away / 37.0 + t * 2.1),
                                    3.0 * sin(away / 52.0 - t * 1.05) + sin(away / 19.0 - t * 1.7));
            vec2 body = vec2(0.0);
            if (m.g + m.b > 0.004) {
                // Her chest rises and widens. Her head rides on it, leans on the neck and turns: what is nearer to the eye goes further.
                vec2 arm = p - vec2(792.0, 455.0);
                body += m.b * vec2(arm.x * 0.006, -1.0) * chest.x;
                body += m.g * (head.xy + vec2(-arm.y, arm.x) * head.z);
                body += bump(p, vec2(797.0, 368.0), vec2(44.0, 58.0)) * vec2(head.w, chest.y);
                float strands = smoothstep(392.0, 455.0, p.y) * (1.0 - smoothstep(468.0, 486.0, p.y)) * smoothstep(26.0, 46.0, away);
                body.x += m.b * strands * chest.z + m.g * (1.0 - smoothstep(180.0, 290.0, p.y)) * chest.w;
                // Her brows, the corners of her lips with a little of the cheeks, then how wide the lips are.
                body.y -= mood.x * (bump(p, vec2(784.0, 340.5), vec2(13.0, 6.0)) + bump(p, vec2(811.0, 340.5), vec2(13.0, 6.0)));
                vec2 corner = vec2(797.0 + outwards * 15.0, 395.5);
                float smile = bump(p, corner, vec2(8.0, 7.0)) + 0.35 * bump(p, corner + vec2(outwards * 9.0, -13.0), vec2(11.0, 9.0));
                body += mood.y * smile * vec2(outwards * 0.6, -1.0) * smoothstep(0.0, 6.0, away);
                body.x += mood.z * (p.x - 797.0) * bump(p, vec2(797.0, 397.0), vec2(20.0, 13.0));
                body *= reach;
            }

            // The room is drawn at a fraction of its size: a slightly sharper copy than the due one keeps up with the painting around it.
            vec2 from = p - waves - body;
            vec3 paint = texture(room, from / ROOM, -0.6).rgb;
            if (m.g > 0.5) {
                if (pieces.x + pieces.y > 0.0) paint = lay(paint, from, vec4(764.0, 342.0, 65.0, 18.0), vec2(pieces.x * 130.0, pieces.y * 36.0));
                if (pieces.z > 0.0) paint = lay(paint, from, vec4(775.0, 387.0, 42.0, 29.0), vec2((pieces.z - 1.0) * 130.0, 108.0));
            }

            // Down to her jaw she is cut out and the window behind her stays where it is. Lower, all moves as one. Towards the rims of the
            // crop the painting itself takes over, so its border never shows.
            float hers = max(m.g, m.b), hat = 0.0;
            vec2 inside = smoothstep(vec2(0.0), vec2(14.0), min(p - WINDOW.xy, WINDOW.xy + WINDOW.zw - p));
            if (inside.x * inside.y > 0.0) {
                float cut = 1.0 - smoothstep(420.0, 446.0, p.y);
                hat = texture(window, (from - WINDOW.xy) / WINDOW.zw).a;
                vec3 behind = texture(window, (p - waves - body * (1.0 - cut) - WINDOW.xy) / WINDOW.zw, -0.6).rgb;
                paint = mix(paint, behind, (1.0 - hat) * cut * inside.x * inside.y);
                hers = mix(hers, hat, cut);
            }

            // The book lights her from below, the candles her hat from the sides. The painting's own colours are what they light.
            paint *= 1.0 + hers * mood.w * tint * exp(-distance(p, vec2(797.0, 560.0)) / 130.0);
            paint *= 1.0 + hat * pieces.w * vec3(1.0, 0.55, 0.2) * smoothstep(50.0, 140.0, away);
            float a = smoothstep(0.004, 0.12, most);
            color = vec4(min(paint, 1.0) * a, a);
        }`;

    const portrait = find("#morgana"), gl = portrait.getContext("webgl2", { powerPreference: "low-power", antialias: false, depth: false });
    // Where the shader takes its values, null until it can draw.
    let uniforms = null;
    if (gl) Promise.all(["room", "motion", "face", "window"].map(name => {
        const picture = Object.assign(new Image(), { src: `images/${name}.webp` });
        return picture.decode().then(() => [name, picture]);
    })).then(pictures => {
        uniforms = prepare(pictures);
        // A laptop that wakes up may have lost what the graphics card was holding. Whoever allows the loss is told when it is over.
        portrait.addEventListener("webglcontextlost", event => { event.preventDefault(); uniforms = null; });
        portrait.addEventListener("webglcontextrestored", () => { uniforms = prepare(pictures); });
    }).catch(() => { });

    function prepare(pictures) {
        const program = gl.createProgram();
        for (const [kind, source] of [[gl.VERTEX_SHADER, VERTEX], [gl.FRAGMENT_SHADER, FRAGMENT]]) {
            const shader = gl.createShader(kind);
            gl.shaderSource(shader, source);
            gl.compileShader(shader);
            gl.attachShader(program, shader);
        }
        gl.linkProgram(program);
        if (!gl.getProgramParameter(program, gl.LINK_STATUS)) return null;
        gl.useProgram(program);
        for (const [unit, [name, picture]] of pictures.entries()) {
            gl.activeTexture(gl.TEXTURE0 + unit);
            gl.bindTexture(gl.TEXTURE_2D, gl.createTexture());
            gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, picture);
            // Drawn at a fraction of their size, the paintings would shimmer without their smaller copies.
            const isPainting = name === "room" || name === "window";
            if (isPainting) gl.generateMipmap(gl.TEXTURE_2D);
            gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, isPainting ? gl.LINEAR_MIPMAP_LINEAR : gl.LINEAR);
            gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
            gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
            gl.uniform1i(gl.getUniformLocation(program, name), unit);
        }
        gl.enable(gl.SCISSOR_TEST);
        return Object.fromEntries(["size", "t", "head", "chest", "mood", "pieces", "reach", "tint"].map(name => [name, gl.getUniformLocation(program, name)]));
    }

    function drawMorgana(t, pose, isAgent) {
        if (!uniforms || gl.isContextLost()) return;
        const [w, h] = fit(portrait, 2);
        gl.viewport(0, 0, w, h);
        // Nothing moves outside of this box, so nothing is even asked there.
        gl.scissor(Math.floor(300 / 1576 * w), Math.floor(168 / 768 * h), Math.ceil(990 / 1576 * w), Math.ceil(520 / 768 * h));
        gl.uniform2f(uniforms.size, w, h);
        gl.uniform1f(uniforms.t, t);
        for (const name of ["head", "chest", "mood", "pieces"]) gl.uniform4fv(uniforms[name], pose[name]);
        // In the widget the room is small and a gesture of a few units would be lost: there she makes it wider. Whole at 1500 pixels.
        gl.uniform1f(uniforms.reach, Math.max(1, Math.min(1.6, 1500 / portrait.clientWidth)));
        gl.uniform3fv(uniforms.tint, isAgent ? [1, .5, .78] : [.88, .68, 1]);
        gl.drawArrays(gl.TRIANGLES, 0, 3);
    }

    // A canvas has as many dots as the screen shows of it, up to a limit that spares the graphics card.
    function fit(canvas, limit) {
        const scale = Math.min(devicePixelRatio, limit), w = Math.round(canvas.clientWidth * scale), h = Math.round(canvas.clientHeight * scale);
        if (canvas.width !== w || canvas.height !== h) { canvas.width = w; canvas.height = h; }
        return [w, h];
    }

    /* ----- What lives in the room: sparks on Morgana's two plumes, bubbles in the cauldron, flames and a star ----- */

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

    function drawMagic(t, seconds, isWaiting, isAgent) {
        const [w, h] = fit(canvas, 1.5);
        // The magic hurries while an answer is awaited and takes the colour of whoever speaks.
        const haste = isWaiting ? 3 : 1, glow = isAgent ? "255,150,205" : "205,170,255";
        brush.setTransform(w / 1576, 0, 0, h / 768, 0, 0);
        brush.clearRect(0, 0, 1576, 768);
        // Every light adds to the ones it crosses.
        brush.globalCompositeOperation = "lighter";

        halo(797, 560, 170, glow, (.13 + .06 * Math.sin(t * 1.4)) * (isWaiting ? 2 : 1));
        for (const [i, [x, y, r]] of FLAMES.entries()) halo(x + Math.sin(t * 7 + i) * .6, y, 46 * r, "255,170,80", .17 + .07 * Math.sin(t * 9 + i * 2) * Math.sin(t * 3.1 + i));

        // Cubed, the light is a brief flash between long darks, as a star twinkles. Two thin rays cross on the point itself.
        const starlight = Math.max(0, Math.sin(2 * Math.PI * t / TWINKLE_SECONDS)) ** 3, [starX, starY] = narrow.matches ? STARS.booklet : STARS.book;
        halo(starX, starY, 7, "215,230,255", starlight * .9);
        brush.fillStyle = `rgba(230,240,255,${starlight * .6})`;
        brush.fillRect(starX - 6, starY - .3, 12, .6);
        brush.fillRect(starX - .3, starY - 6, .6, 12);

        for (const spark of sparks) {
            spark.at += spark.pace * haste * seconds;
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
            bubble.at += bubble.pace * seconds;
            if (bubble.at > 1) { bubble.at = 0; bubble.x = (Math.random() - .5) * 2; }
            const x = 298 + bubble.x * (46 + 18 * bubble.at) + Math.sin(t * 2 + bubble.size) * 4, y = 568 - bubble.at * 150;
            brush.strokeStyle = `rgba(120,215,255,${.6 * Math.max(0, Math.sin(Math.PI * bubble.at))})`;
            brush.lineWidth = 1;
            brush.beginPath();
            brush.arc(x, y, bubble.size * (.5 + bubble.at * .5), 0, 7);
            brush.stroke();
        }
    }

    /* ----- One clock for the whole room ----- */

    // Thirty frames a second are plenty for a face and for candlelight. Fewer do while nothing happens: each one wakes the graphics card.
    const LIVELY = 32, QUIET = 60;
    let lastFrameAt = 0, isQuiet = false;

    function animate(now) {
        if (now - lastFrameAt > (isQuiet && now < blinkAt ? QUIET : LIVELY)) {
            const study = find(".study")?.classList, isWaiting = !!study?.contains("waiting"), isAgent = !!study?.contains("agent");
            // After a pause of the page the room goes on from where it was.
            const seconds = Math.min(.1, (now - lastFrameAt) / 1000), pose = moveMorgana(now, seconds, isWaiting);
            lastFrameAt = now;
            isQuiet = pose.isQuiet;
            drawMorgana(now / 1000, pose, isAgent);
            drawMagic(now / 1000, seconds, isWaiting, isAgent);
        }
        if (!calm.matches) requestAnimationFrame(animate);
    }
    requestAnimationFrame(animate);
})();