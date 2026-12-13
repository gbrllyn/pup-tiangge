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

const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)');

const pageHeading = document.querySelector('main h1');
const barTitle = document.querySelector('.topbar .brand strong');
if (pageHeading && pageHeading.textContent.trim() === barTitle?.textContent.trim()) {
    pageHeading.classList.add('visually-hidden');
    const header = pageHeading.closest('.page-head');
    if (header?.children.length === 1) header.classList.add('title-only');
}

const bottomNav = document.querySelector('[data-bottom-nav]');
if (bottomNav) {
    const items = [...bottomNav.querySelectorAll('a')];
    const initialIndex = Number(bottomNav.dataset.current);
    let navigationTimer;

    const selectTab = index => {
        bottomNav.classList.toggle('has-current', index >= 0);
        bottomNav.style.setProperty('--tab-position', `${(Math.max(index, 0) + .5) * 100 / items.length}%`);
        items.forEach((item, i) => item.classList.toggle('current', i === index));
    };

    bottomNav.addEventListener('click', event => {
        const link = event.target.closest('a');
        if (!link || event.defaultPrevented || event.button !== 0 || event.metaKey ||
            event.ctrlKey || event.altKey || event.shiftKey || reducedMotion.matches ||
            link.href === location.href) return;

        event.preventDefault();
        clearTimeout(navigationTimer);
        selectTab(items.indexOf(link));
        bottomNav.classList.add('is-switching');
        navigationTimer = setTimeout(() => location.assign(link.href), 280);
    });
    window.addEventListener('pageshow', event => {
        if (!event.persisted) return;
        clearTimeout(navigationTimer);
        bottomNav.classList.remove('is-switching');
        selectTab(initialIndex);
    });
}

const toastStack = document.querySelector('[data-toast-stack]');

function activateToast(toast) {
    let remaining = 4750;
    let started = 0;
    let timer;
    const pauseReasons = new Set();

    function dismiss() {
        clearTimeout(timer);
        if (toast.hasAttribute('data-closing')) return;
        toast.dataset.closing = '';
        if (reducedMotion.matches) toast.remove();
        else {
            toast.addEventListener('animationend', event => {
                if (event.animationName === 'toast-out') toast.remove();
            });
            setTimeout(() => toast.remove(), 220);
        }
    }

    function resume(reason) {
        pauseReasons.delete(reason);
        if (pauseReasons.size || timer !== undefined || toast.hasAttribute('data-closing')) return;
        started = performance.now();
        timer = setTimeout(dismiss, remaining);
    }

    function pause(reason) {
        pauseReasons.add(reason);
        if (timer === undefined) return;
        remaining = Math.max(0, remaining - (performance.now() - started));
        clearTimeout(timer);
        timer = undefined;
    }

    toast.addEventListener('pointerenter', event => { if (event.pointerType === 'mouse') pause('hover'); });
    toast.addEventListener('pointerleave', event => { if (event.pointerType === 'mouse') resume('hover'); });
    toast.addEventListener('pointerdown', event => {
        if (event.pointerType === 'mouse') return;
        pause(event.pointerId);
        const finish = end => {
            if (end.pointerId !== event.pointerId) return;
            window.removeEventListener('pointerup', finish);
            window.removeEventListener('pointercancel', finish);
            resume(event.pointerId);
        };
        window.addEventListener('pointerup', finish);
        window.addEventListener('pointercancel', finish);
    });
    toast.addEventListener('focusin', () => pause('focus'));
    toast.addEventListener('focusout', event => { if (!toast.contains(event.relatedTarget)) resume('focus'); });
    toast.querySelector('[data-toast-close]').addEventListener('click', dismiss);
    if (toast.matches(':hover') && matchMedia('(hover: hover)').matches) pause('hover');
    resume();
}

for (const toast of toastStack.querySelectorAll('[data-toast="transient"]')) activateToast(toast);

window.showToast = (type, title, message) => {
    const variant = ['success', 'error', 'warning', 'info'].includes(type) ? type : 'info';
    const template = document.getElementById(`toast-${variant}`);
    const toast = template.content.firstElementChild.cloneNode(true);
    toast.querySelector('.toast-title').textContent = title;
    toast.querySelector('.toast-message').textContent = message;
    toastStack.append(toast);
    activateToast(toast);
};

for (const input of document.querySelectorAll('.input-validation-error')) input.setAttribute('aria-invalid', 'true');
for (const [index, error] of [...document.querySelectorAll('.field-validation-error[data-valmsg-for]')].entries()) {
    const input = error.closest('form')?.elements.namedItem(error.dataset.valmsgFor);
    if (!(input instanceof HTMLElement)) continue;
    error.id ||= `field-error-${index}`;
    const current = input.getAttribute('aria-describedby');
    input.setAttribute('aria-describedby', current ? `${current} ${error.id}` : error.id);
}

let reportingInvalidField = false;
document.addEventListener('invalid', event => {
    if (reportingInvalidField) return;
    reportingInvalidField = true;
    window.showToast('error', 'Check your entries', event.target.validationMessage);
    setTimeout(() => { reportingInvalidField = false; }, 0);
}, true);

const confirmDialog = document.querySelector('[data-confirm-dialog]');
let confirmedForm;
let pendingConfirmation;
document.addEventListener('submit', event => {
    const form = event.target;
    const submitter = event.submitter;
    const message = submitter?.dataset.confirm || form.dataset.confirm;
    if (!message || confirmedForm === form) return;
    if (typeof confirmDialog.showModal !== 'function') {
        if (!window.confirm(message)) event.preventDefault();
        return;
    }
    event.preventDefault();
    if (confirmDialog.open) return;
    pendingConfirmation = { form, submitter };
    confirmDialog.returnValue = 'cancel';
    confirmDialog.querySelector('h2').textContent = message;
    confirmDialog.showModal();
});
confirmDialog.addEventListener('close', () => {
    const pending = pendingConfirmation;
    pendingConfirmation = undefined;
    if (!pending || confirmDialog.returnValue !== 'confirm') return;
    confirmedForm = pending.form;
    try {
        pending.form.requestSubmit(pending.submitter || undefined);
    } finally {
        confirmedForm = undefined;
    }
});

const pendingForms = new Map();
document.addEventListener('submit', event => {
    const form = event.target;
    if (event.defaultPrevented || form.method !== 'post' || form.matches('[data-google-form]')) return;
    if (pendingForms.has(form)) {
        event.preventDefault();
        return;
    }
    const button = event.submitter;
    if (!(button instanceof HTMLButtonElement)) return;

    const original = [...button.childNodes];
    const registration = form.hasAttribute('data-registration');
    pendingForms.set(form, { button, original });
    button.setAttribute('aria-busy', 'true');
    button.textContent = registration ? 'Creating account…' : 'Submitting…';
    // Leave the control enabled until the browser includes its name and value in the POST.
    setTimeout(() => {
        if (pendingForms.has(form)) button.disabled = true;
    }, 0);
});
window.addEventListener('pageshow', () => {
    for (const { button, original } of pendingForms.values()) {
        button.disabled = false;
        button.removeAttribute('aria-busy');
        button.replaceChildren(...original);
    }
    pendingForms.clear();
});

const browseResults = document.querySelector('[data-browse-results]');
if (browseResults) {
    const status = browseResults.querySelector('[data-browse-status]');
    const skeleton = browseResults.querySelector('.browse-skeleton');
    const retry = browseResults.querySelector('[data-browse-retry]');
    let request;
    async function loadResults() {
        request?.abort();
        const controller = new AbortController();
        request = controller;
        browseResults.setAttribute('aria-busy', 'true');
        status.textContent = 'Loading marketplace results…';
        skeleton.hidden = false;
        retry.hidden = true;
        try {
            const response = await fetch(browseResults.dataset.browseResults, { signal: controller.signal });
            if (!response.ok) throw new Error('Marketplace results could not be loaded');
            const content = await response.text();
            if (controller.signal.aborted) return;
            browseResults.innerHTML = content;
        } catch (error) {
            if (controller.signal.aborted) return;
            status.textContent = 'Marketplace results could not be loaded.';
            skeleton.hidden = true;
            retry.hidden = false;
        } finally {
            if (request === controller && !controller.signal.aborted)
                browseResults.setAttribute('aria-busy', 'false');
        }
    }
    retry.addEventListener('click', loadResults);
    window.addEventListener('pagehide', () => request?.abort());
    window.addEventListener('pageshow', event => {
        if (event.persisted && browseResults.getAttribute('aria-busy') === 'true') loadResults();
    });
    loadResults();
}

const productLike = document.querySelector('[data-product-like]');
if (productLike) {
    const button = productLike.querySelector('button');
    const total = productLike.querySelector('[data-like-count]');
    const label = productLike.querySelector('[data-like-label]');
    const notice = productLike.querySelector('[data-like-error]');
    const nextValue = productLike.elements.namedItem('liked');
    let pending = false;

    function renderLike(liked, count) {
        button.setAttribute('aria-pressed', String(liked));
        nextValue.value = String(!liked);
        total.textContent = String(count);
        label.textContent = count + (count === 1 ? ' like' : ' likes');
    }

    productLike.addEventListener('submit', async event => {
        event.preventDefault();
        if (pending) return;
        const liked = button.getAttribute('aria-pressed') === 'true';
        const count = Number(total.textContent);
        const payload = new URLSearchParams(new FormData(productLike));
        pending = true;
        button.disabled = true;
        button.setAttribute('aria-busy', 'true');
        notice.textContent = '';
        renderLike(!liked, Math.max(0, count + (liked ? -1 : 1)));
        try {
            const response = await fetch(productLike.action, {
                method: 'POST', body: payload, headers: { Accept: 'application/json' }
            });
            if (response.redirected || response.status === 401) {
                renderLike(liked, count);
                window.location.assign(productLike.dataset.loginUrl);
                return;
            }
            if (!response.ok) throw new Error();
            const state = await response.json();
            renderLike(state.liked, state.count);
        } catch {
            renderLike(liked, count);
            notice.textContent = 'Your like could not be updated. Try again.';
        } finally {
            pending = false;
            button.disabled = false;
            button.removeAttribute('aria-busy');
        }
    });
}

const productReviews = document.querySelector('[data-product-reviews]');
if (productReviews) {
    let request;
    async function loadReviews(url, pageLink) {
        request?.abort();
        const active = new AbortController();
        request = active;
        productReviews.setAttribute('aria-busy', 'true');
        const status = productReviews.querySelector('[data-review-page-status]');
        if (status) {
            status.hidden = false;
            status.textContent = 'Loading reviews…';
        }
        try {
            const response = await fetch(url, { signal: active.signal });
            if (!response.ok) throw new Error();
            const content = await response.text();
            if (active.signal.aborted) return;
            productReviews.innerHTML = content;
            if (pageLink) {
                const heading = document.getElementById('product-reviews-heading');
                heading.tabIndex = -1;
                heading.focus();
                history.replaceState(null, '', pageLink);
            }
        } catch {
            if (active.signal.aborted) return;
            if (status) {
                status.textContent = 'Reviews could not be loaded. Try the page link again.';
            } else {
                const retry = document.createElement('button');
                retry.type = 'button';
                retry.className = 'button outline';
                retry.textContent = 'Retry';
                retry.addEventListener('click', () => loadReviews(url), { once: true });
                const message = document.createElement('p');
                message.setAttribute('role', 'status');
                message.textContent = 'Reviews could not be loaded.';
                productReviews.replaceChildren(message, retry);
            }
        } finally {
            if (request === active) productReviews.setAttribute('aria-busy', 'false');
        }
    }

    productReviews.addEventListener('click', event => {
        const link = event.target.closest('[data-review-page]');
        if (!link || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
        event.preventDefault();
        loadReviews(link.dataset.reviewPage, link.href);
    });
    if (productReviews.dataset.reviewsUrl) loadReviews(productReviews.dataset.reviewsUrl);
}
