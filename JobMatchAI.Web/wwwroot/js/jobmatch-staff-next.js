(() => {
  document.querySelectorAll('[data-staff-list]').forEach(list => {
    const search = list.querySelector('[data-staff-search]');
    const status = list.querySelector('[data-staff-status]');
    const empty = list.querySelector('[data-staff-empty]');
    const rows = Array.from(list.querySelectorAll('[data-staff-row]'));
    function filter() {
      const query = (search?.value || '').trim().toLowerCase();
      let visible = 0;
      rows.forEach(row => {
        const text = (row.textContent || '').toLowerCase();
        const match = text.includes(query) && (!status?.value || row.dataset.status === status.value);
        row.hidden = !match;
        if (match) visible++;
      });
      if (empty) empty.hidden = visible !== 0 || (!query && !status?.value);
    }
    search?.addEventListener('input', filter);
    status?.addEventListener('change', filter);
    filter();
  });
})();
