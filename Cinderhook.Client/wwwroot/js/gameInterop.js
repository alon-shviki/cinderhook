// World rendering, camera, particles, sound and input. Logical view 540 x 720; world y grows downward.
(() => {
    const W = 540, H = 720, TAU = Math.PI * 2;
    // order of GameEventType
    const EV = { jumped: 0, landed: 1, hooked: 2, released: 3, shot: 4, kicked: 5, kickHit: 6, enemyHit: 7, enemyKilled: 8, hurt: 9, lava: 10, floor: 11, reloaded: 12, over: 13 };
    // input bits, mirrored in Game.razor
    const BIT = { left: 1, right: 2, up: 4, down: 8, jump: 16, hook: 32, shoot: 64, kick: 128, pause: 256, lost: 512 };
    const KEYS = { KeyA: 'left', ArrowLeft: 'left', KeyD: 'right', ArrowRight: 'right', KeyW: 'up', ArrowUp: 'up', KeyS: 'down', ArrowDown: 'down',
        Space: 'jump', ShiftLeft: 'hook', ShiftRight: 'hook', KeyQ: 'shoot', KeyF: 'kick', KeyE: 'kick',
        KeyK: 'hook', KeyJ: 'shoot', KeyL: 'kick' };
    const calm = matchMedia('(prefers-reduced-motion: reduce)').matches;

    let canvas, ctx, playing = false, lastFrame = null;
    let camY = null, shake = 0, shakeTime = 0, squash = 0, wasDiving = false;
    let sparks = [], texts = [], trail = [], banner = null;

    // ── input ──
    const keys = new Set(), touches = new Map(); // pointerId -> action bits
    let mouseBits = 0, latched = 0, mouse = null, mouseMoved = -1e9;

    // a press is latched until the next frame reads it, so a tap between frames is not lost
    function press(bits) { latched |= bits; }
    function release() { keys.clear(); touches.clear(); mouseBits = latched = 0; document.querySelectorAll('.on').forEach(e => e.classList.remove('on')); }

    function readInput() {
        let bits = latched | mouseBits;
        for (const code of keys) bits |= BIT[KEYS[code]];
        for (const b of touches.values()) bits |= b;
        latched = 0;
        const aiming = mouse && (mouseBits || performance.now() - mouseMoved < 2000);
        if (!aiming) return [bits, null, null];
        const r = canvas.getBoundingClientRect();
        return [bits, (mouse.x - r.left) / r.width * W, (mouse.y - r.top) / r.height * H + (camY ?? 0)];
    }

    function padBits(pad, e) {
        const r = pad.getBoundingClientRect();
        const x = (e.clientX - r.left) / r.width * 2 - 1, y = (e.clientY - r.top) / r.height * 2 - 1;
        return (x < -0.25 ? BIT.left : x > 0.25 ? BIT.right : 0) | (y < -0.4 ? BIT.up : y > 0.4 ? BIT.down : 0);
    }

    function initInput() {
        addEventListener('keydown', e => {
            unlockAudio();
            if (e.code === 'KeyP' || e.code === 'Escape') { if (!e.repeat) press(BIT.pause); return; }
            if (e.ctrlKey || e.metaKey || e.altKey) return; // browser shortcuts
            const screen = document.querySelector('.screen');
            if (screen) { // menus: up/down move focus, everything else stays native
                if (e.code === 'ArrowUp' || e.code === 'ArrowDown') {
                    const b = [...screen.querySelectorAll('button')];
                    const i = b.indexOf(document.activeElement), d = e.code === 'ArrowDown' ? 1 : -1;
                    b[i < 0 ? 0 : (i + d + b.length) % b.length]?.focus();
                    e.preventDefault();
                } else if (e.repeat && (e.code === 'Space' || e.code === 'Enter')) e.preventDefault();
                return;
            }
            const action = KEYS[e.code];
            if (!action) return;
            e.preventDefault();
            if (!e.repeat) { keys.add(e.code); press(BIT[action]); }
        });
        addEventListener('keyup', e => {
            keys.delete(e.code);
            if (e.code === 'Space' && playing) e.preventDefault(); // must not click a focused button
        });

        // mouse: left shoots, right hooks (mouse events fire per button, pointer events don't)
        const button = e => e.button === 0 ? BIT.shoot : e.button === 2 ? BIT.hook : 0;
        addEventListener('mousedown', e => {
            unlockAudio();
            if (!playing || e.target.closest('button')) return; // anywhere: the cursor may stray off the tower
            mouse = { x: e.clientX, y: e.clientY };
            mouseBits |= button(e);
            press(button(e));
            e.preventDefault();
        });
        addEventListener('mouseup', e => { mouseBits &= ~button(e); });
        addEventListener('mousemove', e => { mouse = { x: e.clientX, y: e.clientY }; mouseMoved = performance.now(); });
        addEventListener('contextmenu', e => e.preventDefault());

        // touch: preventDefault on pointerdown also suppresses the emulated mouse events
        addEventListener('pointerdown', e => {
            unlockAudio();
            // a mouse means no touch buttons, also on laptops with a touchscreen
            if (e.pointerType === 'mouse') { document.body.classList.remove('touch'); return; }
            document.body.classList.add('touch');
            mouse = null;
            if (!playing) return;
            const pad = e.target.closest('[data-pad]'), act = e.target.closest('[data-act]');
            if (!pad && !act) return;
            const bits = pad ? padBits(pad, e) : BIT[act.dataset.act];
            touches.set(e.pointerId, bits);
            press(bits);
            act?.classList.add('on');
            e.preventDefault();
        });
        addEventListener('pointermove', e => {
            if (e.pointerType === 'mouse') document.body.classList.remove('touch');
            const pad = touches.has(e.pointerId) && e.target.closest('[data-pad]');
            if (pad) touches.set(e.pointerId, padBits(pad, e));
        });
        const up = e => { touches.delete(e.pointerId); e.target.closest?.('[data-act]')?.classList.remove('on'); };
        addEventListener('pointerup', up);
        addEventListener('pointercancel', up);

        const blur = () => { release(); latched = BIT.lost; };
        addEventListener('blur', blur);
        document.addEventListener('visibilitychange', () => { if (document.hidden) blur(); });
    }

    // ── sound (synthesised) ──
    let audio = null, muted = localStorage.getItem('ch_muted') === '1';

    function unlockAudio() {
        audio ??= new AudioContext();
        if (audio.state === 'suspended') audio.resume();
    }

    function tone(type, from, to, dur, vol) {
        const t = audio.currentTime, o = audio.createOscillator(), g = audio.createGain();
        o.type = type;
        o.frequency.setValueAtTime(from, t);
        o.frequency.exponentialRampToValueAtTime(to, t + dur);
        g.gain.setValueAtTime(vol, t);
        g.gain.exponentialRampToValueAtTime(0.001, t + dur);
        o.connect(g).connect(audio.destination);
        o.start(t);
        o.stop(t + dur);
    }

    const SFX = {
        [EV.jumped]: () => tone('square', 220, 440, 0.1, 0.05),
        [EV.hooked]: () => tone('triangle', 900, 1400, 0.07, 0.12),
        [EV.shot]: () => tone('sawtooth', 500, 80, 0.09, 0.09),
        [EV.kickHit]: () => tone('square', 180, 40, 0.14, 0.18),
        [EV.enemyKilled]: () => { tone('square', 500, 1000, 0.09, 0.08); tone('sawtooth', 160, 40, 0.22, 0.12); },
        [EV.hurt]: () => tone('sawtooth', 300, 60, 0.3, 0.18),
        [EV.lava]: () => { tone('sawtooth', 90, 500, 0.35, 0.18); tone('square', 60, 30, 0.4, 0.15); },
        [EV.floor]: () => [523, 659, 784].forEach((f, i) => setTimeout(() => tone('triangle', f, f, 0.25, 0.15), i * 90)),
    };

    // ── effects ──
    function burst(x, y, color, n, speed = 160, gravity = 500) {
        if (calm) n = Math.ceil(n / 4);
        for (let i = 0; i < n && sparks.length < 300; i++) {
            const a = Math.random() * TAU, v = speed * (0.3 + Math.random() * 0.7);
            sparks.push({ x, y, vx: Math.cos(a) * v, vy: Math.sin(a) * v, g: gravity, life: 0.25 + Math.random() * 0.35, size: 2 + Math.random() * 3, color });
        }
    }

    const quake = px => { if (!calm && px >= shake * shakeTime / 0.25) { shake = px; shakeTime = 0.25; } };

    function onEvent(type, x, y, value, kicked) {
        if (!muted && audio) SFX[type]?.();
        if (type === EV.jumped) burst(x, y + 16, '#c9a58f', 6, 90);
        if (type === EV.landed) { squash = 1; burst(x, y + 16, '#c9a58f', 8, 110); if (wasDiving) quake(4); }
        if (type === EV.hooked) burst(x, y, '#ffe08a', 8, 140, 0);
        if (type === EV.shot) burst(x, y, '#fff2b0', 4, 120, 0);
        if (type === EV.kickHit) burst(x, y, '#ffffff', 12, 260);
        if (type === EV.enemyHit) burst(x, y, '#ffd0a0', 5);
        if (type === EV.enemyKilled) {
            burst(x, y, '#ff9a3c', 24, 280);
            texts.push({ x, y, s: '+' + value, life: 0.9 });
            quake(kicked ? 6 : 3);
        }
        if (type === EV.hurt) { burst(x, y, '#ff4d5e', 16, 240); quake(8); }
        if (type === EV.lava) { burst(x, y + 16, '#ffb02e', 30, 320); quake(10); }
        if (type === EV.floor) { banner = { s: 'Floor ' + value, life: 1.8 }; burst(x, y, '#ffe08a', 30, 300); }
    }

    // ── drawing ──
    function fit() {
        const stage = canvas.parentElement;
        const scale = Math.min(stage.clientWidth / W, stage.clientHeight / H);
        canvas.style.width = W * scale + 'px';
        canvas.style.height = H * scale + 'px';
        canvas.width = Math.round(W * scale * (devicePixelRatio || 1));
        canvas.height = Math.round(H * scale * (devicePixelRatio || 1));
        if (lastFrame) render(lastFrame, 0); // resizing clears the canvas
    }

    function disc(x, y, r, color) {
        ctx.fillStyle = color;
        ctx.beginPath();
        ctx.arc(x, y, r, 0, TAU);
        ctx.fill();
    }

    function line(x1, y1, x2, y2, color, width) {
        ctx.strokeStyle = color;
        ctx.lineWidth = width;
        ctx.beginPath();
        ctx.moveTo(x1, y1);
        ctx.lineTo(x2, y2);
        ctx.stroke();
    }

    function backdrop() {
        const sky = ctx.createLinearGradient(0, 0, 0, H);
        sky.addColorStop(0, '#120d18');
        sky.addColorStop(1, '#2a1216');
        ctx.fillStyle = sky;
        ctx.fillRect(0, 0, W, H);
        // two brick layers with parallax give the climb a sense of speed
        for (const [depth, bw, bh, color] of [[0.3, 90, 46, '#1d1420'], [0.6, 136, 70, '#261a27']]) {
            ctx.strokeStyle = color;
            ctx.lineWidth = 3;
            const offset = -(camY * depth) % (bh * 2);
            for (let row = -2; row * bh + offset < H; row++) {
                const y = row * bh + offset;
                line(0, y, W, y, color, 3);
                for (let x = (row & 1) * bw / 2; x < W; x += bw) line(x, y, x, y + bh, color, 3);
            }
        }
    }

    function walls() {
        for (const x of [0, W - 8]) {
            ctx.fillStyle = '#4a3038';
            ctx.fillRect(x, 0, 8, H);
            for (let y = -(camY % 40) - 40; y < H; y += 40) { ctx.fillStyle = '#2b1a20'; ctx.fillRect(x, y, 8, 3); }
        }
    }

    function ledge(x, y, w, floor) {
        ctx.fillStyle = floor ? '#7a5230' : '#57404a';
        ctx.fillRect(x, y, w, floor ? 18 : 12);
        ctx.fillStyle = floor ? '#ffd35a' : '#d99a7a';
        ctx.fillRect(x, y, w, 3);
        if (floor) {
            ctx.fillStyle = '#ffe9b0';
            ctx.font = 'bold 14px system-ui, sans-serif';
            ctx.fillText('FLOOR ' + (floor + 1), W / 2, y + 16);
        }
    }

    function ring(x, y, target, t) {
        ctx.strokeStyle = target ? '#ffe45c' : '#c8b9a6';
        ctx.lineWidth = target ? 4 : 3;
        ctx.beginPath();
        ctx.arc(x, y, 8, 0, TAU);
        ctx.stroke();
        if (!target) return;
        ctx.save(); // spinning brackets mark the ring a press would grab
        ctx.translate(x, y);
        ctx.rotate(calm ? 0 : t * 2.5);
        ctx.lineWidth = 2.5;
        for (let i = 0; i < 4; i++) {
            ctx.beginPath();
            ctx.arc(0, 0, 16, i * TAU / 4, i * TAU / 4 + 0.8);
            ctx.stroke();
        }
        ctx.restore();
    }

    function enemy(x, y, kind, state, timer, flash, vx, px, t) {
        const windup = state === 1, lit = flash > 0 || (windup && Math.floor(t * 16) % 2 === 0);
        ctx.save();
        ctx.translate(x + (windup && !calm ? Math.sin(t * 70) * 1.5 : 0), y);
        const face = Math.sign(vx || px - x) || 1;
        if (kind === 0) { // crawler
            const step = state === 1 ? 0 : Math.sin(t * (state === 2 ? 40 : 14)) * 3;
            for (const i of [-8, 0, 8]) line(i, 4, i + (i ? Math.sign(i) * 3 : 0) + step, 9, '#e8735a', 2.5);
            ctx.fillStyle = lit ? '#ffffff' : '#c0392f';
            ctx.beginPath();
            ctx.ellipse(0, 1, 13, 10, 0, Math.PI, 0);
            ctx.lineTo(13, 5);
            ctx.lineTo(-13, 5);
            ctx.fill();
            ctx.strokeStyle = '#ff9a7a';
            ctx.lineWidth = 1.5;
            ctx.stroke();
            disc(face * 7, -1, 2.5, '#ffe45c');
        } else { // wisp
            const bob = calm ? 0 : Math.sin(t * 5 + x) * 2;
            const g = ctx.createRadialGradient(0, bob, 2, 0, bob, 22);
            g.addColorStop(0, 'rgba(120, 220, 255, 0.7)');
            g.addColorStop(1, 'rgba(120, 220, 255, 0)');
            disc(0, bob, 22, g);
            disc(0, bob, 11, lit ? '#ffffff' : '#7fd4f5');
            disc(face * 2 - 4, bob - 1, 2.5, '#10202e');
            disc(face * 2 + 4, bob - 1, 2.5, '#10202e');
        }
        if (windup) {
            ctx.fillStyle = '#ffe45c';
            ctx.font = 'bold 20px system-ui, sans-serif';
            ctx.fillText('!', 0, -18);
        }
        ctx.restore();
    }

    function hero(x, y, vx, vy, facing, grounded, kickTime, invuln, diving, t) {
        if (invuln > 0 && Math.floor(t * 14) % 2) ctx.globalAlpha = 0.35;
        // scarf trails the recent positions
        ctx.strokeStyle = '#ff6a2a';
        ctx.lineCap = 'round';
        ctx.lineWidth = 6;
        ctx.beginPath();
        ctx.moveTo(x, y - 6);
        trail.forEach((p, i) => ctx.lineTo(p.x - facing * i * 2.5, p.y - 6 + i * 0.8));
        ctx.stroke();

        const stretch = grounded ? -squash * 0.3 : Math.min(0.2, Math.abs(vy) / 3000);
        ctx.save();
        ctx.translate(x, y + 16);
        ctx.scale(1 - stretch, 1 + stretch);
        const run = grounded && Math.abs(vx) > 20 ? Math.sin(t * 22) * 6 : 0;
        if (kickTime > 0) {
            line(0, -10, diving ? 0 : facing * 22, diving ? 10 : -6, '#ffe9c8', 7);
            ctx.strokeStyle = 'rgba(255, 255, 255, 0.7)';
            ctx.lineWidth = 3;
            ctx.beginPath();
            const a = diving ? Math.PI / 2 : facing > 0 ? 0 : Math.PI;
            ctx.arc(0, -10, 28, a - 0.7, a + 0.7);
            ctx.stroke();
        } else {
            line(-4, -9, -4 - run, 0, '#e8d3b8', 5);
            line(4, -9, 4 + run, 0, '#e8d3b8', 5);
        }
        ctx.fillStyle = '#f2e4cf';
        ctx.beginPath();
        ctx.roundRect(-10, -26, 20, 18, 7);
        ctx.fill();
        disc(0, -27, 8, '#f2e4cf');
        ctx.fillStyle = '#2a1a22';
        ctx.fillRect(facing > 0 ? 0 : -7, -30, 7, 4);
        ctx.restore();
        ctx.globalAlpha = 1;
    }

    function lava(y, t) {
        const top = y - camY;
        if (top > H) { // off screen: warn how close it is
            const heat = Math.max(0.12, 1 - (top - H) / 600);
            const g = ctx.createLinearGradient(0, H - 70, 0, H);
            g.addColorStop(0, 'rgba(255, 90, 20, 0)');
            g.addColorStop(1, `rgba(255, 90, 20, ${heat * 0.7})`);
            ctx.fillStyle = g;
            ctx.fillRect(0, H - 70, W, 70);
            return;
        }
        const heat = ctx.createLinearGradient(0, top - 90, 0, top);
        heat.addColorStop(0, 'rgba(255, 110, 20, 0)');
        heat.addColorStop(1, 'rgba(255, 110, 20, 0.45)');
        ctx.fillStyle = heat;
        ctx.fillRect(0, top - 90, W, 90);
        const body = ctx.createLinearGradient(0, top, 0, top + 160);
        body.addColorStop(0, '#ff8a1f');
        body.addColorStop(1, '#8c1c10');
        ctx.fillStyle = body;
        ctx.beginPath();
        ctx.moveTo(0, H + 100);
        for (let x = 0; x <= W; x += 18) ctx.lineTo(x, top + (calm ? 0 : Math.sin(x * 0.05 + t * 3) * 4 + Math.sin(x * 0.11 - t * 5) * 2));
        ctx.lineTo(W, H + 100);
        ctx.fill();
        if (!calm && Math.random() < 0.4) sparks.push({ x: Math.random() * W, y, vx: (Math.random() - 0.5) * 30, vy: -40 - Math.random() * 90, g: -20, life: 0.8, size: 2.5, color: '#ffb02e' });
    }

    // layout mirrors Game.Snapshot(): header(26), ledges(4), rings(2), enemies(7), bullets(4), events(4)
    function render(f, dt) {
        const [x, y, vx, vy, facing, grounded, hooked, hx, hy, kickTime, invuln, diving, ammo, reload, lavaY, hitStop,
            hasTarget, tx, ty, paused, dead, ledges, rings, enemies, bullets, events] = f;
        const t = performance.now() / 1000;
        const sim = hitStop > 0 || paused ? 0 : dt; // hit-stop and pause freeze the effects

        // camera: player at 60% of the height, smoothed, never losing them
        const want = y - H * 0.6;
        camY = camY === null ? want : camY + (want - camY) * (1 - Math.exp(-9 * dt));
        camY = Math.max(y - H + 80, Math.min(y - 80, camY));

        let p = 26;
        const L = p; p += ledges * 4;
        const R = p; p += rings * 2;
        const E = p; p += enemies * 7;
        const B = p; p += bullets * 4;
        if (dt) {
            const kicked = Array.from({ length: events }, (_, i) => f[p + i * 4]).includes(EV.kickHit);
            for (let i = 0; i < events; i++) onEvent(f[p + i * 4], f[p + i * 4 + 1], f[p + i * 4 + 2], f[p + i * 4 + 3], kicked);
        }
        wasDiving = !!diving;

        const scale = canvas.width / W;
        ctx.setTransform(scale, 0, 0, scale, 0, 0);
        ctx.textAlign = 'center';
        backdrop();

        shakeTime = Math.max(0, shakeTime - dt);
        const amp = shake * shakeTime / 0.25;
        ctx.save();
        ctx.translate((Math.random() * 2 - 1) * amp, (Math.random() * 2 - 1) * amp - camY);

        for (let i = L; i < R; i += 4) ledge(f[i], f[i + 1], f[i + 2], f[i + 3]);
        for (let i = R; i < E; i += 2) ring(f[i], f[i + 1], hasTarget && f[i] === tx && f[i + 1] === ty, t);
        if (hasTarget && !hooked) {
            ctx.setLineDash([3, 9]);
            line(x, y, tx, ty, 'rgba(255, 228, 92, 0.45)', 2);
            ctx.setLineDash([]);
        }
        if (hooked) { // dark outline + bright core keeps the rope readable on any background
            line(x, y - 4, hx, hy, '#1a0d08', 6);
            line(x, y - 4, hx, hy, '#ffd98a', 3);
            disc(hx, hy, 5, '#fff2b0');
        }
        for (let i = E; i < B; i += 7) enemy(f[i], f[i + 1], f[i + 2], f[i + 3], f[i + 4], f[i + 5], f[i + 6], x, t);
        for (let i = B; i < p; i += 4) {
            line(f[i] - f[i + 2] * 0.022, f[i + 1] - f[i + 3] * 0.022, f[i], f[i + 1], '#ffb347', 4);
            disc(f[i], f[i + 1], 3, '#ffffff');
        }

        if (sim) {
            trail.unshift({ x, y });
            trail.length = Math.min(trail.length, 7);
            squash = Math.max(0, squash - sim * 7);
        }
        if (!dead) {
            hero(x, y, vx, vy, facing, grounded, kickTime, invuln, diving, t);
            if (reload > 0 || ammo < 6) { // ammo pips by the player, so eyes stay on the action
                for (let i = 0; i < 6; i++) {
                    ctx.fillStyle = reload > 0 ? (i < (1 - reload) * 6 ? '#8d7a70' : '#3a2a30') : i < ammo ? '#ffd98a' : '#3a2a30';
                    ctx.fillRect(x - 17 + i * 6, y + 21, 4, 4);
                }
            }
        }

        sparks = sparks.filter(s => (s.life -= sim) > 0);
        for (const s of sparks) {
            s.vy += s.g * sim;
            s.x += s.vx * sim;
            s.y += s.vy * sim;
            ctx.globalAlpha = Math.min(1, s.life * 4);
            ctx.fillStyle = s.color;
            ctx.fillRect(s.x - s.size / 2, s.y - s.size / 2, s.size, s.size);
        }
        ctx.font = 'bold 20px system-ui, sans-serif';
        texts = texts.filter(s => (s.life -= sim) > 0);
        for (const s of texts) {
            ctx.globalAlpha = Math.min(1, s.life * 2);
            ctx.fillStyle = '#ffe9b0';
            ctx.fillText(s.s, s.x, s.y - 20 - (0.9 - s.life) * 40);
        }
        ctx.globalAlpha = 1;

        ctx.save();
        ctx.translate(0, camY);
        lava(lavaY, t);
        ctx.restore();
        ctx.restore();
        walls();

        if (banner && (banner.life -= sim) > 0) {
            ctx.globalAlpha = Math.min(1, banner.life);
            ctx.fillStyle = '#ffe9b0';
            ctx.font = 'bold 56px Georgia, serif';
            ctx.fillText(banner.s, W / 2, 190);
            ctx.globalAlpha = 1;
        }
        if (playing && mouse && performance.now() - mouseMoved < 2000) { // crosshair
            const r = canvas.getBoundingClientRect();
            const mx = (mouse.x - r.left) / r.width * W, my = (mouse.y - r.top) / r.height * H;
            ctx.strokeStyle = '#fff';
            ctx.lineWidth = 1.5;
            ctx.beginPath();
            ctx.arc(mx, my, 7, 0, TAU);
            ctx.stroke();
            disc(mx, my, 1.5, '#fff');
        }
    }

    window.gameInterop = {
        start(dotnet) {
            canvas = document.getElementById('view');
            ctx = canvas.getContext('2d', { alpha: false });
            if (matchMedia('(pointer: coarse)').matches) document.body.classList.add('touch');
            new ResizeObserver(fit).observe(canvas.parentElement);
            initInput();
            let last = null;
            requestAnimationFrame(function tick(ts) {
                requestAnimationFrame(tick);
                const elapsed = last === null ? 0 : Math.min(0.05, (ts - last) / 1000);
                last = ts;
                // synchronous both ways: input read, simulated and drawn in the same frame
                lastFrame = dotnet.invokeMethod('Tick', elapsed, ...readInput());
                render(lastFrame, elapsed);
            });
        },
        reset() { camY = null; shake = shakeTime = squash = 0; sparks = []; texts = []; trail = []; banner = null; },
        setPlaying(on) {
            playing = on;
            release();
            document.body.classList.toggle('playing', on);
        },
        setMuted(on) { muted = on; localStorage.setItem('ch_muted', on ? '1' : '0'); },
        focusScreen() { setTimeout(() => document.querySelector('.screen [data-focus]')?.focus({ preventScroll: true }), 0); },
    };
})();
