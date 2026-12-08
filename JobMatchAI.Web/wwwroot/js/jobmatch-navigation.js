// Native details provides the toggle without JavaScript; Escape restores focus.
const navigation = document.querySelector('[data-navigation]');
if (navigation) {
    document.addEventListener('keydown', (event) => {
        if (event.key === 'Escape' && navigation.open) {
            navigation.open = false;
            navigation.querySelector('summary').focus();
        }
    });
    document.addEventListener('click', (event) => {
        if (navigation.open && !navigation.contains(event.target)) navigation.open = false;
    });
}
