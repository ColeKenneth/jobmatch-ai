(() => {
    const ideas = document.querySelector('[data-assistant-ideas]');
    if (!ideas || !window.matchMedia) return;
    const screen = window.matchMedia('(max-width: 900px)');
    let mobile = screen.matches;
    if (mobile) ideas.open = false;
    screen.addEventListener('change', event => {
        if (mobile !== event.matches) { mobile = event.matches; ideas.open = !mobile; }
    });
})();
