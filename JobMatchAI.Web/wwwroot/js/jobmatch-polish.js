(() => {
    const draft = document.querySelector('#post-body');
    const output = document.querySelector('[data-jm-post-preview]');
    const job = document.querySelector('.composer select[name="jobId"]');
    const jobOutput = document.querySelector('[data-jm-job-preview]');
    function updateDraft() {
        if (output && draft) output.textContent = draft.value.trim() || 'Write your announcement above to see how it will look.';
        if (jobOutput && job) { jobOutput.hidden = !job.value; jobOutput.textContent = job.value ? 'Attached vacancy: ' + job.selectedOptions[0]?.textContent : ''; }
    }
    draft?.addEventListener('input', updateDraft); job?.addEventListener('change', updateDraft); updateDraft();
    document.querySelectorAll('[data-jm-cert-name]').forEach(button => button.addEventListener('click', () => {
        const field = document.querySelector('#jm-cert-name'); if(!field) return;
        field.value = button.dataset.jmCertName; field.scrollIntoView({block:'center'}); field.focus();
    }));
    const photo = document.querySelector('#photo'); const preview = document.querySelector('[data-jm-photo-preview]');
    if(photo && preview) {
        const previous = [...preview.childNodes].map(node => node.cloneNode(true)); let url;
        function restore(){ if(url){URL.revokeObjectURL(url); url=undefined;} preview.replaceChildren(...previous.map(node => node.cloneNode(true))); }
        photo.addEventListener('change', () => {
            restore(); const file = photo.files?.[0]; if(!file || !['image/jpeg','image/png'].includes(file.type) || file.size > 2*1024*1024) return;
            url=URL.createObjectURL(file); const img=document.createElement('img'); img.alt='Selected profile photo preview'; img.width=112; img.height=112; img.src=url;
            img.addEventListener('error', restore, {once:true}); preview.replaceChildren(img);
        }); window.addEventListener('pagehide', () => { if(url) URL.revokeObjectURL(url); });
    }
    document.querySelectorAll('.jm-otp-input').forEach(field => field.addEventListener('input', () => { const clean=field.value.replace(/[^0-9]/g,'').slice(0,6); if(field.value!==clean) field.value=clean; }));
})();
