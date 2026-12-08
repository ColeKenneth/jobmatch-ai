document.querySelectorAll("[data-password]").forEach((button) =>
  button.addEventListener("click", () => {
    const input = button.parentElement.querySelector("input");
    const show = input.type === "password";
    input.type = show ? "text" : "password";
    button.textContent = show ? "Hide" : "Show";
    button.setAttribute("aria-label", show ? "Hide password" : "Show password");
  }),
);
if ("serviceWorker" in navigator)
  navigator.serviceWorker.register("/jobmatch-sw.js").catch(() => {});

(() => {
  const search = document.querySelector('[data-thread-search]');
  search?.addEventListener('input', () => {
    const query = search.value.trim().toLocaleLowerCase();
    document.querySelectorAll('[data-thread-title]').forEach(row => { row.hidden = !row.dataset.threadTitle.includes(query); });
  });
  document.querySelectorAll('[data-enter-send]').forEach(input => input.addEventListener('keydown', event => {
    if(event.key === 'Enter' && !event.isComposing && event.keyCode !== 229) {
      event.preventDefault();
      if(input.value.trim()) input.form?.requestSubmit();
    }
  }));
  document.querySelectorAll('[data-confirm-action]').forEach(button => button.addEventListener('click', event => {
    if(!window.confirm(button.dataset.confirmAction)) event.preventDefault();
  }));
  const scroll = document.querySelector('[data-message-scroll]');
  if(scroll) scroll.scrollTop = scroll.scrollHeight;
  // Links such as "#create" open the collapsible panel they point to.
  const openTarget = id => {
    const target = id && document.getElementById(id);
    if(target?.tagName === 'DETAILS') { target.open = true; target.querySelector('summary')?.focus(); }
  };
  openTarget(location.hash.slice(1));
  window.addEventListener('hashchange', () => openTarget(location.hash.slice(1)));
  document.querySelectorAll('[data-open-details]').forEach(link => link.addEventListener('click', () => openTarget(link.dataset.openDetails)));
  // Job board: on wide screens a card opens in the side panel; on phones the link opens the full job page.
  const wide = window.matchMedia('(min-width: 1100px)');
  document.querySelectorAll('[data-panel-href]').forEach(link => link.addEventListener('click', event => {
    if(wide.matches && link.dataset.panelHref && !event.ctrlKey && !event.metaKey && !event.shiftKey && event.button === 0) {
      event.preventDefault();
      location.assign(link.dataset.panelHref);
    }
  }));
  document.querySelectorAll('[data-autosubmit]').forEach(select => select.addEventListener('change', () => select.form?.requestSubmit()));
  // Feed likes update in place; without scripts the form posts and returns to the same post.
  document.querySelectorAll('[data-like-form]').forEach(form => form.addEventListener('submit', async event => {
    event.preventDefault();
    const button = form.querySelector('button');
    button.disabled = true;
    try {
      const response = await fetch(form.action, { method: 'POST', body: new FormData(form), headers: { Accept: 'application/json' } });
      if (!response.ok) throw new Error('like failed');
      const result = await response.json();
      button.setAttribute('aria-pressed', result.liked ? 'true' : 'false');
      button.querySelector('span').textContent = result.liked ? 'Liked' : 'Like';
      const id = form.action.split('/').at(-2);
      const count = document.querySelector(`[data-like-count="${id}"]`);
      if (count) count.textContent = `${result.likes} ${result.likes === 1 ? 'like' : 'likes'}`;
    } catch { form.submit(); }
    finally { button.disabled = false; }
  }));
  // Close an open "⋯" menu when clicking elsewhere or pressing Escape.
  document.addEventListener('click', event => document.querySelectorAll('.post-menu[open]').forEach(menu => { if(!menu.contains(event.target)) menu.open = false; }));
  document.addEventListener('keydown', event => { if(event.key === 'Escape') document.querySelectorAll('.post-menu[open]').forEach(menu => { menu.open = false; menu.querySelector('summary')?.focus(); }); });
})();
