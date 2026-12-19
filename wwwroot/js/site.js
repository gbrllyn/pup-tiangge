for (const input of document.querySelectorAll('input[type=file][data-max-mb]')) {
    const error = document.createElement('span');
    error.setAttribute('role', 'alert');
    input.closest('label').after(error);
    input.addEventListener('change', () => {
        const limit = Number(input.dataset.maxMb);
        const file = input.files[0];
        const oversized = file?.size > limit * 1024 * 1024;
        if (input.dataset.qrError) {
            const invalid = file && (file.size >= limit * 1024 * 1024 || !/\.(jpe?g|png)$/i.test(file.name));
            error.textContent = invalid ? input.dataset.qrError : '';
            input.setCustomValidity(error.textContent);
            return;
        }
        error.textContent = oversized ? `File is too large. Maximum size is ${limit} MB.` : '';
        input.setCustomValidity(error.textContent);
    });
}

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
const reviewHighlights = document.querySelector('[data-review-highlights-area]');
if (productReviews && reviewHighlights) {
    const feedback = document.querySelector('[data-review-feedback]');
    let opener;
    let pagingRequest;
    let saving = false;

    function reviewFeedback(message, retry) {
        feedback.textContent = message;
        feedback.hidden = !message;
        if (retry) {
            const button = document.createElement('button');
            button.className = 'button outline';
            button.type = 'button';
            button.textContent = 'Retry';
            button.addEventListener('click', retry, { once: true });
            feedback.append(' ', button);
        }
    }

    function prepareDialog() {
        const dialog = productReviews.querySelector('[data-review-dialog]');
        if (!dialog) return;
        const form = dialog.querySelector('form');
        const comment = form.elements.namedItem('Comment');
        const counter = dialog.querySelector('[data-review-counter]');
        const submit = form.querySelector('[type="submit"]');
        const lengthHelp = dialog.querySelector('[data-review-length-help]');
        function update() {
            const tooLong = comment.value.length > comment.maxLength;
            counter.textContent = comment.value.length + '/' + comment.maxLength;
            lengthHelp.hidden = !tooLong;
            submit.disabled = saving || tooLong || !form.querySelector('input[name="Rating"]:checked');
        }
        form.addEventListener('input', update);
        dialog.addEventListener('close', () => {
            if (opener?.isConnected) opener.focus();
            opener = undefined;
        });
        dialog.addEventListener('click', event => {
            if (event.target.closest('[data-close-review]')) dialog.close();
            if (event.target !== dialog) return;
            const box = dialog.getBoundingClientRect();
            if (event.clientX < box.left || event.clientX > box.right ||
                event.clientY < box.top || event.clientY > box.bottom) dialog.close();
        });
        update();
        if (dialog.dataset.openOnLoad) dialog.showModal();
        return update;
    }

    let updateDialog = prepareDialog();

    async function fetchReviewFragments(url, signal) {
        const response = await fetch(url, { signal });
        if (!response.ok) throw new Error('Reviews could not be loaded.');
        const markup = new DOMParser().parseFromString(await response.text(), 'text/html');
        const highlights = markup.querySelector('[data-review-highlight-fragment]');
        const detail = markup.querySelector('[data-review-detail-fragment]');
        if (!highlights || !detail) throw new Error('Reviews could not be loaded.');
        return { highlights: highlights.content, detail: detail.content };
    }

    async function refreshReviews(successMessage) {
        pagingRequest?.abort();
        const request = new AbortController();
        pagingRequest = request;
        productReviews.setAttribute('aria-busy', 'true');
        reviewHighlights.setAttribute('aria-busy', 'true');
        try {
            const parts = await fetchReviewFragments(productReviews.dataset.reviewsUrl, request.signal);
            if (request.signal.aborted) return;
            reviewHighlights.replaceChildren(parts.highlights);
            productReviews.replaceChildren(parts.detail);
            updateDialog = prepareDialog();
            reviewFeedback(successMessage || '');
            if (successMessage) reviewHighlights.querySelector('[data-open-review]')?.focus({ preventScroll: true });
        } catch {
            if (request.signal.aborted) return;
            if (!productReviews.querySelector('[data-review-content]')) {
                productReviews.replaceChildren();
                reviewHighlights.replaceChildren();
            }
            reviewFeedback(successMessage ? successMessage + ' The updated reviews could not be loaded.' :
                'Reviews could not be loaded.', () => refreshReviews(successMessage));
        } finally {
            if (pagingRequest === request) {
                productReviews.setAttribute('aria-busy', 'false');
                reviewHighlights.setAttribute('aria-busy', 'false');
            }
        }
    }

    productReviews.addEventListener('submit', async event => {
        const form = event.target;
        if (!form.matches('[data-review-form]')) return;
        event.preventDefault();
        if (saving || !form.reportValidity()) return;
        saving = true;
        const dialog = form.closest('dialog');
        const submit = form.querySelector('[type="submit"]');
        const error = form.querySelector('[data-review-form-error]');
        error.hidden = true;
        updateDialog?.();
        submit.textContent = 'Submitting…';
        form.setAttribute('aria-busy', 'true');
        try {
            const response = await fetch(form.action, {
                method: 'POST', body: new URLSearchParams(new FormData(form)), headers: { Accept: 'application/json' }
            });
            if (response.redirected || response.status === 401) {
                window.location.assign(productReviews.dataset.reviewLogin);
                return;
            }
            if (!response.ok) {
                const result = response.status === 422 ? await response.json() : null;
                throw new Error(result?.message || 'Your review could not be saved. Try again.');
            }
            const message = form.elements.namedItem('ReviewId') ? 'Review updated.' : 'Review published.';
            dialog.close();
            await refreshReviews(message);
        } catch (failure) {
            error.textContent = failure.message === 'Failed to fetch'
                ? 'Your review could not be saved. Check your connection and try again.' : failure.message;
            error.hidden = false;
        } finally {
            saving = false;
            form.removeAttribute('aria-busy');
            submit.textContent = 'Submit';
            updateDialog?.();
        }
    });

    productReviews.addEventListener('click', async event => {
        const link = event.target.closest('[data-review-more]');
        if (!link || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
        event.preventDefault();
        if (link.getAttribute('aria-disabled') === 'true') return;
        pagingRequest?.abort();
        const request = new AbortController();
        pagingRequest = request;
        const status = productReviews.querySelector('[data-review-list-status]');
        status.textContent = 'Loading more reviews…';
        link.setAttribute('aria-disabled', 'true');
        try {
            const { detail } = await fetchReviewFragments(link.dataset.reviewMore, request.signal);
            if (request.signal.aborted) return;
            const items = productReviews.querySelector('[data-review-items]');
            const seen = new Set([...items.children].map(item => item.dataset.reviewId));
            const nextItems = [...detail.querySelector('[data-review-items]').children]
                .filter(item => !seen.has(item.dataset.reviewId));
            items.append(...nextItems);
            productReviews.querySelector('[data-review-paging]').replaceWith(detail.querySelector('[data-review-paging]'));
            status.textContent = nextItems.length ? 'More reviews loaded.' : 'You’ve reached the end of the reviews.';
            if (nextItems[0]) {
                nextItems[0].tabIndex = -1;
                nextItems[0].focus({ preventScroll: true });
            }
        } catch {
            if (!request.signal.aborted) status.textContent = 'More reviews could not be loaded. Try again.';
        } finally {
            link.removeAttribute('aria-disabled');
        }
    });

    document.addEventListener('click', event => {
        const button = event.target.closest('[data-open-review]');
        if (!button) return;
        const dialog = productReviews.querySelector('[data-review-dialog]');
        if (!dialog?.showModal || dialog.open) return;
        opener = button;
        dialog.showModal();
    });

    function stepReview(step) {
        const carousel = reviewHighlights.querySelector('[data-review-carousel]');
        const slides = [...carousel.querySelectorAll('[data-review-slide]')];
        if (slides.length < 2) return;
        const current = slides.findIndex(slide => !slide.hidden);
        slides[current].hidden = true;
        slides[(current + step + slides.length) % slides.length].hidden = false;
    }

    reviewHighlights.addEventListener('click', event => {
        const arrow = event.target.closest('[data-review-step]');
        if (arrow) stepReview(Number(arrow.dataset.reviewStep));
    });
    reviewHighlights.addEventListener('keydown', event => {
        if (!event.target.closest('[data-review-carousel]') || !['ArrowLeft', 'ArrowRight'].includes(event.key)) return;
        event.preventDefault();
        stepReview(event.key === 'ArrowLeft' ? -1 : 1);
    });
    let swipeOrigin;
    reviewHighlights.addEventListener('pointerdown', event => {
        if (event.pointerType !== 'touch' || !event.target.closest('[data-review-carousel]')) return;
        swipeOrigin = { x: event.clientX, y: event.clientY, id: event.pointerId };
    });
    reviewHighlights.addEventListener('pointerup', event => {
        if (swipeOrigin?.id !== event.pointerId) return;
        const dx = event.clientX - swipeOrigin.x;
        const dy = event.clientY - swipeOrigin.y;
        swipeOrigin = undefined;
        if (Math.abs(dx) > 35 && Math.abs(dx) > Math.abs(dy)) stepReview(dx > 0 ? -1 : 1);
    });
    reviewHighlights.addEventListener('pointercancel', () => { swipeOrigin = undefined; });

    if (productReviews.dataset.reviewInitial === 'true') refreshReviews();
}
