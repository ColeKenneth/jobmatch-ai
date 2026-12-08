/* Progressive controls: original names, values and server validation stay intact. */
(() => {
    const enhancedDates = new WeakSet();

    // Native selects are used globally; do not replace or hide them.
    function enhanceDate(input) {
        if (
            !globalThis.flatpickr ||
            enhancedDates.has(input) ||
            input.disabled ||
            input.readOnly ||
            input.hasAttribute('data-native-control')
        )
            return;
        const initial = input.defaultValue;
        const picker = flatpickr(input, {
            dateFormat: 'Y-m-d',
            altInput: false,
            allowInput: true,
            disableMobile: false,
            minDate: input.getAttribute('min') || undefined,
            maxDate: input.getAttribute('max') || undefined,
            monthSelectorType: 'static',
            ariaDateFormat: 'F j, Y',
            animate: !globalThis.matchMedia?.('(prefers-reduced-motion: reduce)').matches,
            onReady: (_dates, _value, calendar) => {
                if (calendar.isMobile) return;
                calendar.calendarContainer.classList.add('jobmatch-calendar');
                for (const [selector, amount, label] of [
                    ['.flatpickr-prev-month', -1, 'Previous month'],
                    ['.flatpickr-next-month', 1, 'Next month'],
                ]) {
                    const arrow = calendar.calendarContainer.querySelector(selector);
                    arrow.setAttribute('role', 'button');
                    arrow.setAttribute('aria-label', label);
                    arrow.setAttribute('tabindex', '0');
                    arrow.addEventListener('keydown', (event) => {
                        if (event.key === 'Enter' || event.key === ' ') {
                            event.preventDefault();
                            calendar.changeMonth(amount);
                        }
                    });
                }
            },
        });
        if (!picker) return;
        enhancedDates.add(input);
        input.setAttribute('placeholder', 'YYYY-MM-DD');
        input.setAttribute('pattern', '\\d{4}-\\d{2}-\\d{2}');
        input.form?.addEventListener('reset', () => {
            // Run after native reset so display and submitted ISO value agree.
            setTimeout(() => picker.setDate(initial || null, false), 0);
        });
    }

    function initialize() {
        document.querySelectorAll('main input[type="date"]').forEach(enhanceDate);
    }

    initialize();
    document.addEventListener('livewire:navigated', initialize);
})();
