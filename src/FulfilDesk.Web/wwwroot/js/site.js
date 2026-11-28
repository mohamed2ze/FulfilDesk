document.addEventListener('click', event => {
    if (event.target.closest('[data-print]')) window.print();
});

document.addEventListener('submit', event => {
    const button = event.submitter;
    if (!button || event.target.method !== 'post' || event.target.matches('[data-download]')) return;

    // Disable after the browser captures the form values.
    requestAnimationFrame(() => {
        button.disabled = true;
        button.textContent = button.dataset.busy || 'Saving…';
    });
});

const batchToggle = document.querySelector('#batch-select-all');
if (batchToggle) {
    const selections = [...document.querySelectorAll('input[form="batch-assign"]')];
    const count = document.querySelector('#batch-count');
    const updateSelection = () => {
        const selected = selections.filter(input => input.checked).length;
        batchToggle.checked = selected === selections.length;
        batchToggle.indeterminate = selected > 0 && selected < selections.length;
        count.textContent = `${selected} selected`;
    };
    batchToggle.hidden = false;
    batchToggle.addEventListener('change', () => {
        selections.forEach(input => { input.checked = batchToggle.checked; });
        updateSelection();
    });
    selections.forEach(input => input.addEventListener('change', updateSelection));
    window.addEventListener('pageshow', updateSelection);
    updateSelection();
}
