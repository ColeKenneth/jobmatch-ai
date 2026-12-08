// Optional player enhancement. Native controls and the written guides work without JS.
document.querySelectorAll('[data-intro-player]').forEach((player) => {
    const video = player.querySelector('[data-intro-video]');
    const play = player.querySelector('[data-intro-play]');
    const status = player.querySelector('[data-intro-status]');
    const error = player.querySelector('[data-intro-error]');
    const finish = player.querySelector('[data-intro-finish]');
    if (!video || !play || !status || !error || !finish) return;

    const setStatus = (text) => {
        status.textContent = text;
    };
    play.hidden = false;
    play.addEventListener('click', async () => {
        play.disabled = true;
        setStatus('Opening video…');
        try {
            await video.play();
            play.hidden = true;
            error.hidden = true;
            video.focus({ preventScroll: true });
        } catch {
            play.hidden = false;
            error.hidden = false;
            setStatus('Use the controls to retry');
        } finally {
            play.disabled = false;
        }
    });
    video.addEventListener('playing', () => {
        play.hidden = true;
        error.hidden = true;
        finish.hidden = true;
        setStatus('Now playing');
    });
    video.addEventListener('waiting', () => {
        if (!video.paused) setStatus('Loading video…');
    });
    video.addEventListener('pause', () => {
        if (video.ended) return;
        play.hidden = false;
        play.setAttribute('aria-label', 'Resume JobMatchAI introduction');
        setStatus('Paused · take your time');
    });
    video.addEventListener('ended', () => {
        play.hidden = false;
        play.setAttribute('aria-label', 'Replay JobMatchAI introduction');
        finish.hidden = false;
        setStatus('Thanks for watching');
    });
    video.addEventListener('error', () => {
        play.hidden = true;
        error.hidden = false;
        setStatus('Video unavailable');
    });
});
