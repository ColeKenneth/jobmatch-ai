// Jay-Jay, the JobMatch cat: a floating robot cat that opens a Messenger-style chat with the AI assistant.
// The conversation lives in the server session (/portal/assistant), shared with the full-screen assistant page.
(() => {
    const root = document.querySelector('[data-catchat]');
    if (!root) return;

    const $ = (selector) => root.querySelector(selector);
    const toggle = $('[data-catchat-toggle]');
    const panel = $('[data-catchat-panel]');
    const log = $('[data-catchat-log]');
    const hello = $('[data-catchat-hello]');
    const tip = $('[data-catchat-tip]');
    const phrase = tip?.querySelector('[data-cat-phrase]');
    const badge = $('[data-catchat-badge]');
    const form = $('[data-catchat-form]');
    const input = form?.elements.message;
    let consent = false;
    let loading = false;
    const note = $('[data-catchat-note]');
    const send = form?.querySelector('.catchat-send');
    const signedIn = root.dataset.signedIn === 'true';
    const reducedMotion = globalThis.matchMedia?.('(prefers-reduced-motion: reduce)');
    const store = {
        get(key) { try { return sessionStorage.getItem(key); } catch { return null; } },
        set(key, value) { try { sessionStorage.setItem(key, value); } catch { /* storage unavailable */ } },
        local(key, value) { try { return value === undefined ? localStorage.getItem(key) : localStorage.setItem(key, value); } catch { return null; } }
    };
    const errors = {
        history_limit: "This session has reached its chat limit. Sign out to begin a new session. Your history is still here.",
        setup_needed: 'The assistant isn’t set up yet. Please tell the Placement Office.',
        quota_exceeded: 'I’ve hit my usage limit for now. Please try again later.',
        connection_failed: 'I can’t reach the AI service right now. Please try again shortly.',
        reply_limit: 'That answer got too long. Try asking one part at a time.',
        reply_filtered: 'I couldn’t answer that one. Try rephrasing your question.'
    };
    let loaded = false;
    let busy = false;
    let isOpen = false;
    let moodTimer = 0;

    function setMood(mood, settleAfter) {
        root.dataset.mood = mood;
        clearTimeout(moodTimer);
        if (settleAfter) moodTimer = setTimeout(() => { root.dataset.mood = 'idle'; }, settleAfter);
    }

    // ---------- Open and close ----------
    function open(focus = true) {
        isOpen = true;
        panel.hidden = false;
        // Let the panel render once before adding the class, so the opening animation plays.
        setTimeout(() => { if (isOpen) root.classList.add('is-open'); }, 20);
        toggle.setAttribute('aria-expanded', 'true');
        badge.hidden = true;
        if (tip) tip.hidden = true;
        store.set('catchat-open', '1');
        setMood('happy', 1600);
        if (signedIn && !busy && !loading) load();
        if (focus) setTimeout(() => (input && !input.disabled ? input : panel.querySelector('a, button'))?.focus(), 180);
        if (hello.hidden) scrollDown(); else log.scrollTop = 0;
    }
    function close() {
        isOpen = false;
        root.classList.remove('is-open');
        toggle.setAttribute('aria-expanded', 'false');
        store.set('catchat-open', '0');
        setTimeout(() => { if (!isOpen) { panel.hidden = true; showTip(); } }, reducedMotion?.matches ? 0 : 220);
    }
    toggle.addEventListener('click', () => (isOpen ? close() : open()));
    $('[data-catchat-close]').addEventListener('click', () => { close(); toggle.focus(); });
    document.addEventListener('keydown', (event) => {
        if (event.key === 'Escape' && isOpen) { close(); toggle.focus(); }
    });

    // ---------- Tips from the cat ----------
    const lines = [
        'Hi, I’m Jay-Jay! Your next chapter starts here.',
        'One application at a time. You’ve got this!',
        'Small steps today can build a brighter tomorrow.',
        'Your skills grow with every challenge you take on.',
        'Practice your interview with me. Let’s build your confidence!',
        'Kaya mo ’yan! Keep learning and moving forward.',
        'Your career journey is yours. Progress at your own pace.',
        'Ready for your next opportunity? I’m here to help.'
    ];
    let index = 0;
    let tipDismissed = false;
    function showTip() {
        if (tip && phrase && !isOpen && !tipDismissed) tip.hidden = false;
    }
    if (tip && phrase) {
        // Dismissal lasts for this page only; old persistent flags no longer hide tips forever.
        setTimeout(showTip, 1800);
        setInterval(() => {
            if (document.hidden || isOpen || tipDismissed || reducedMotion?.matches) return;
            index = (index + 1) % lines.length;
            phrase.textContent = lines[index];
        }, 15000);
    }
    tip?.querySelector('[data-catchat-tip-close]')?.addEventListener('click', () => {
        tipDismissed = true;
        tip.hidden = true;
    });

    // ---------- Messages ----------
    function scrollDown() { log.scrollTop = log.scrollHeight; }
    // Light formatting for replies, built from DOM nodes (never innerHTML): **bold**, bullet lines, and links
    // for JobMatchAI's own pages. Everything else stays plain text.
    const token = /\*\*(.+?)\*\*|(\/(?:jobs|skills|feed|employers|getting-started|about|forgot-password|portal\/[a-z0-9-]+(?:\/[a-z0-9-]+)?)(?=[\s.,;:!?)*]|$))/g;
    function rich(target, text) {
        text.split('\n').forEach((raw, index) => {
            if (index > 0) target.append('\n');
            const line = raw.replace(/^\s*[*-]\s+/, '• ');
            let last = 0;
            for (const match of line.matchAll(token)) {
                target.append(line.slice(last, match.index));
                if (match[1]) {
                    const strong = document.createElement('strong');
                    strong.textContent = match[1];
                    target.append(strong);
                } else {
                    const link = document.createElement('a');
                    link.href = match[2];
                    link.textContent = match[2];
                    target.append(link);
                }
                last = match.index + match[0].length;
            }
            target.append(line.slice(last));
        });
    }
    function bubble(role, text) {
        const message = document.createElement('p');
        message.className = `catchat-msg ${role === 'user' ? 'me' : role === 'error' ? 'error' : 'bot'}`;
        if (role === 'bot') rich(message, text); else message.textContent = text;
        log.append(message);
        scrollDown();
        return message;
    }
    function typing() {
        const dots = document.createElement('p');
        dots.className = 'catchat-msg bot catchat-typing';
        dots.setAttribute('aria-label', 'Jay-Jay is typing');
        dots.innerHTML = '<i></i><i></i><i></i>';
        log.append(dots);
        scrollDown();
        return dots;
    }
    function resetConversation() {
        log.querySelectorAll('.catchat-msg:not(.catchat-hello .catchat-msg)').forEach((message) => message.remove());
        hello.hidden = false;
    }

    if (!signedIn || !form) {
        store.set('catchat-open', '0');
        return;
    }

    const csrf = form.querySelector('input[name="_token"], input[name="__RequestVerificationToken"]')?.value;
    async function call(method, url, body) {
        const response = await fetch(url, {
            method,
            credentials: 'same-origin',
            headers: { Accept: 'application/json', 'Content-Type': 'application/json', 'X-CSRF-TOKEN': csrf },
            body: body ? JSON.stringify(body) : undefined
        });
        if (response.status === 401 || response.redirected) throw new Error('Your session has ended. Refresh the page and sign in again.');
        if (response.status === 429) throw new Error('That’s a lot of messages! Please wait a minute.');
        if (!response.ok) {
            const failure = await response.json().catch(() => ({}));
            throw new Error(errors[failure.error_code] ?? 'I couldn’t answer just now. Your message is still in the box, so you can try again.');
        }
        return response.json();
    }

    async function load() {
        loading = true;
        send.disabled = true;
        try {
            const state = await call('GET', '/portal/assistant/state');
            consent = state.consent === true;
            resetConversation();
            loaded = true;
            input.disabled = !state.configured;
            if (state.messages.length) {
                hello.hidden = true;
                state.messages.forEach((turn) => bubble(turn.role === 'user' ? 'user' : 'bot', turn.text));
            }
            send.disabled = !state.configured || !input.value.trim();
            if (!state.configured) {
                input.disabled = true;
                send.disabled = true;
                note.textContent = errors.setup_needed;
            }
        } catch (error) {
            loaded = false;
            send.disabled = true;
            note.textContent = error.message;
        } finally { loading = false; resize(); }
    }

    function resize() {
        send.disabled = busy || loading || !loaded || input.disabled || !input.value.trim();
        input.style.height = 'auto';
        input.style.height = `${Math.min(120, input.scrollHeight)}px`;
    }
    input.addEventListener('input', () => {
        resize();
        if (!busy) setMood(input.value.trim() ? 'typing' : 'idle');
    });
    input.addEventListener('keydown', (event) => {
        if (event.key !== 'Enter' || event.shiftKey || event.isComposing || event.keyCode === 229) return;
        event.preventDefault();
        if (!send.disabled) form.requestSubmit();
    });
    root.querySelectorAll('[data-catchat-prompt]').forEach((chip) => chip.addEventListener('click', () => {
        if (busy || loading || !loaded || input.disabled) return;
        input.value = chip.dataset.catchatPrompt;
        resize();
        form.requestSubmit();
    }));

    form.addEventListener('submit', async (event) => {
        event.preventDefault();
        const message = input.value.trim();
        if (busy || send.disabled || !message || input.disabled) return;
        if (!consent && !window.confirm("Use Jay-Jay with Google Gemini? Your message and recent chat history will be sent to Google for AI replies during this session. Do not include passwords or personal identifiers. Select OK to continue or Cancel to keep your draft.")) return;
        busy = true;
        send.disabled = true;
        input.readOnly = true;
        hello.hidden = true;
        const pendingMessage = bubble('user', message);
        input.value = '';
        resize();
        const dots = typing();
        setMood('thinking');
        note.textContent = 'Jay-Jay is thinking…';
        try {
            const data = await call('POST', '/portal/assistant', { message, consent: '1' });
            dots.remove();
            if (typeof data.reply !== "string" || !data.reply.trim()) throw new Error("No usable reply received. Please try again.");
            bubble('bot', data.reply);
            consent = true;
            note.textContent = 'AI can make mistakes. Check important advice.';
            setMood('happy', 2600);
            if (!isOpen) badge.hidden = false;
        } catch (error) {
            dots.remove();
            pendingMessage.remove();
            bubble('error', error.message);
            input.value = message;
            resize();
            note.textContent = 'Your message is back in the box.';
            setMood('concerned', 4000);
        } finally {
            busy = false;
            input.readOnly = false;
            resize();
            if (isOpen) input.focus({preventScroll:true});
        }
    });

    $('[data-catchat-new]')?.addEventListener('click', async () => {
        if (busy) return;
        try {
            await call('DELETE', '/portal/assistant', {});
            resetConversation();
            consent = false;
            note.textContent = 'New chat started. Earlier messages were cleared from JobMatchAI.';
            setMood('happy', 1500);
        } catch (error) {
            note.textContent = error.message;
        }
    });

    resize();
    if (store.get('catchat-open') === '1') open(false);
})();
