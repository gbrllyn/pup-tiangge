for (const form of document.querySelectorAll('[data-wizard="true"]')) {
    const steps = [...form.querySelectorAll('[data-step]')];
    const labels = [...form.querySelectorAll('[data-step-label]')];
    if (steps.length < 2) continue;

    const show = (index, focus = true) => {
        steps.forEach((step, i) => { step.hidden = i !== index; });
        labels.forEach((label, i) => {
            label.classList.toggle('current', i === index);
            if (i === index) label.setAttribute('aria-current', 'step');
            else label.removeAttribute('aria-current');
        });
        if (focus) {
            const heading = steps[index].querySelector('h2');
            heading.tabIndex = -1;
            heading.focus();
        }
    };

    form.classList.add('with-wizard');
    show(0, false);
    form.querySelector('[data-next]').addEventListener('click', () => {
        const invalid = [...steps[0].querySelectorAll('input, select, textarea')]
            .find(field => !field.validity.valid);
        if (invalid) invalid.reportValidity();
        else show(1);
    });
    form.querySelector('[data-prev]').addEventListener('click', () => show(0));
}

document.addEventListener('submit', event => {
    const message = event.submitter?.dataset.confirm || event.target.dataset.confirm;
    if (message && !window.confirm(message)) event.preventDefault();
});
