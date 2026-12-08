(() => {
  const guide = document.querySelector('.jm-guide');
  if (!guide) return;
  const tabs = [...guide.querySelectorAll('.jg-nav a')];
  function select(tab) {
    tabs.forEach(item => {
      item.classList.toggle('jg-selected', item === tab);
      if (item === tab) item.setAttribute('aria-current', 'location');
      else item.removeAttribute('aria-current');
    });
  }
  function sync() { select(tabs.find(tab => tab.hash === location.hash) || tabs[0]); }
  window.addEventListener('hashchange', sync);
  sync();
})();
