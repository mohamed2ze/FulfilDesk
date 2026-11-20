document.addEventListener('click', event => {
    if (event.target.closest('[data-print]')) window.print();
});
document.addEventListener('submit', event => {
    const button = event.submitter;
    if (!button || event.target.matches('[data-download]')) return;
    // Disable after the browser captures the form values. No API or token storage in JS.
    requestAnimationFrame(() => {
        button.disabled = true;
        button.textContent = button.dataset.busy || 'Saving…';
    });
});
