(() => {
  const metric = document.getElementById('ops-metric');
  const rows = [...document.querySelectorAll('[data-month]')];
  function update() {
    const key = metric.value;
    const values = rows.map(r => Number(r.dataset[key]) || 0);
    const max = Math.max(1, ...values);
    rows.forEach((r, i) => { const p = r.querySelector('progress'); p.max = max; p.value = values[i]; r.querySelector('strong').textContent = values[i]; });
  }
  metric?.addEventListener('change', update);
  document.getElementById('ops-print')?.addEventListener('click', () => window.print());
})();
