(() => {
  let installEvent = null;
  const dialog = document.getElementById('jm-install-dialog');
  const status = dialog?.querySelector('[data-jm-install-status]');
  const installed = () => matchMedia('(display-mode: standalone)').matches || navigator.standalone === true;
  window.addEventListener('beforeinstallprompt', e => { e.preventDefault(); installEvent = e; });
  window.addEventListener('appinstalled', () => { installEvent = null; if (status) status.textContent = 'JobMatchAI has been installed.'; });
  document.querySelectorAll('[data-jm-install]').forEach(button => button.addEventListener('click', async () => {
    if (!installed() && installEvent) {
      const prompt = installEvent; installEvent = null;
      try { await prompt.prompt(); const choice = await prompt.userChoice; if (choice.outcome === 'accepted') return; } catch { /* show manual guide */ }
    }
    if (status) status.textContent = installed() ? 'You are already using the installed app.' : !window.isSecureContext ? 'This address is not secure. Use the deployed HTTPS website to install.' : 'Choose the instructions for your device.';
    if (dialog && typeof dialog.showModal === 'function') dialog.showModal();
    else if (dialog) dialog.setAttribute('open','');
  }));
})();
