// 2026-10-08: site-wide image lightbox / slider (vanilla JS, no library). Loaded by _Layout and
// _ExamLayout. Opt-in by markup:
//   <a href="/full.jpg" data-lightbox data-lightbox-group="wo-before" data-lightbox-caption="قبل · 2026-10-01"><img src="/thumb.jpg"></a>
//   <img src="/q.png" data-lightbox tabindex="0" role="button">
// - Full-size URL: data-lightbox-src, else the link's href, else the <img>'s src.
// - Group: every [data-lightbox] with the same data-lightbox-group (document order) is one slider;
//   no group = a single image.
// - Only images open here: an <a> whose URL is not an image (PDF invoice …) keeps its normal
//   behaviour (new tab), and is skipped from its group. data-lightbox-type="image" forces image
//   (blob: previews). Ctrl/Shift/Cmd/middle click also keep the browser's default.
// - Caption: data-lightbox-caption, else the thumbnail's alt.
// Labels come from data-* attributes on this <script> tag (localized in the layout).
(function () {
    'use strict';

    var script = document.currentScript;
    var T = {
        dialog: (script && script.dataset.textDialog) || 'عارض الصور',
        close: (script && script.dataset.textClose) || 'إغلاق',
        prev: (script && script.dataset.textPrev) || 'الصورة السابقة',
        next: (script && script.dataset.textNext) || 'الصورة التالية',
        original: (script && script.dataset.textOriginal) || 'فتح الأصل',
        error: (script && script.dataset.textError) || 'تعذّر تحميل الصورة'
    };

    var IMAGE_EXT = /\.(jpe?g|jfif|png|gif|webp|bmp|avif|svg|heic|heif)$/i;
    var MIN_SCALE = 1, MAX_SCALE = 5, CLICK_SCALE = 2.5;

    function isRtl() { return (document.documentElement.getAttribute('dir') || '').toLowerCase() === 'rtl'; }

    function fullSrc(el) {
        var explicit = el.getAttribute('data-lightbox-src');
        if (explicit) return explicit;
        if (el.tagName === 'A') return el.href;
        return el.currentSrc || el.src || '';
    }

    function isImageTrigger(el) {
        if (el.getAttribute('data-lightbox-type') === 'image') return true;
        if (el.tagName === 'IMG' && !el.hasAttribute('data-lightbox-src')) return true;
        var src = fullSrc(el);
        if (!src) return false;
        if (/^(blob|data:image)/i.test(src)) return true;
        try { return IMAGE_EXT.test(new URL(src, location.href).pathname); } catch (e) { return false; }
    }

    function captionOf(el) {
        var c = el.getAttribute('data-lightbox-caption');
        if (c) return c;
        var img = el.tagName === 'IMG' ? el : el.querySelector('img');
        return (img && img.alt) || '';
    }

    // ---------------------------------------------------------------- DOM (built once, lazily)
    var root, stage, img, spinner, errorBox, counter, captionEl, originalLink, prevBtn, nextBtn, closeBtn;

    function button(cls, label, svgPath) {
        var b = document.createElement('button');
        b.type = 'button';
        b.className = cls;
        b.setAttribute('aria-label', label);
        b.title = label;
        b.innerHTML = '<svg viewBox="0 0 24 24" width="22" height="22" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="' + svgPath + '"/></svg>';
        return b;
    }

    function build() {
        if (root) return;
        root = document.createElement('div');
        root.className = 'lbx';
        root.setAttribute('role', 'dialog');
        root.setAttribute('aria-modal', 'true');
        root.setAttribute('aria-label', T.dialog);
        root.hidden = true;

        var top = document.createElement('div');
        top.className = 'lbx-top';
        counter = document.createElement('span');
        counter.className = 'lbx-counter';
        counter.setAttribute('dir', 'ltr');
        counter.setAttribute('aria-live', 'polite');
        var spacer = document.createElement('span');
        spacer.className = 'lbx-spacer';
        originalLink = document.createElement('a');
        originalLink.className = 'lbx-original';
        originalLink.target = '_blank';
        originalLink.rel = 'noopener';
        originalLink.textContent = T.original;
        closeBtn = button('lbx-btn lbx-close', T.close, 'M6 6l12 12M18 6L6 18');
        top.appendChild(counter);
        top.appendChild(spacer);
        top.appendChild(originalLink);
        top.appendChild(closeBtn);

        stage = document.createElement('div');
        stage.className = 'lbx-stage';
        img = document.createElement('img');
        img.className = 'lbx-img';
        img.alt = '';
        img.draggable = false;
        spinner = document.createElement('div');
        spinner.className = 'lbx-spinner';
        spinner.setAttribute('aria-hidden', 'true');
        errorBox = document.createElement('div');
        errorBox.className = 'lbx-error';
        errorBox.setAttribute('role', 'alert');
        errorBox.textContent = T.error;
        stage.appendChild(img);
        stage.appendChild(spinner);
        stage.appendChild(errorBox);

        // Chevron "pointing toward its own edge": prev sits at inline-start, next at inline-end;
        // CSS mirrors both paths in RTL so the arrows always point outward.
        prevBtn = button('lbx-btn lbx-nav lbx-prev', T.prev, 'M15 18l-6-6 6-6');
        nextBtn = button('lbx-btn lbx-nav lbx-next', T.next, 'M9 18l6-6-6-6');

        captionEl = document.createElement('div');
        captionEl.className = 'lbx-caption';

        root.appendChild(top);
        root.appendChild(stage);
        root.appendChild(prevBtn);
        root.appendChild(nextBtn);
        root.appendChild(captionEl);
        document.body.appendChild(root);

        closeBtn.addEventListener('click', close);
        prevBtn.addEventListener('click', function () { go(-1); });
        nextBtn.addEventListener('click', function () { go(1); });
        img.addEventListener('load', onLoad);
        img.addEventListener('error', onError);
        stage.addEventListener('pointerdown', onPointerDown);
        stage.addEventListener('pointermove', onPointerMove);
        stage.addEventListener('pointerup', onPointerUp);
        stage.addEventListener('pointercancel', onPointerCancel);
        stage.addEventListener('wheel', onWheel, { passive: false });
        root.addEventListener('click', function (e) {
            // Backdrop clicks outside the stage (top bar gap, caption area, around the arrows).
            if (e.target === root) close();
        });
    }

    // ---------------------------------------------------------------- state
    var items = [], index = 0, trigger = null, loadToken = 0;
    var scale = 1, tx = 0, ty = 0;
    var savedOverflow = null;

    function open(list, start, from) {
        build();
        items = list;
        trigger = from;
        root.setAttribute('dir', isRtl() ? 'rtl' : 'ltr');
        root.hidden = false;
        // Pages scroll either the body or the layout's <main>; the fixed overlay blocks both, and
        // locking <html>/<body> stops the background from moving on mobile.
        savedOverflow = [document.documentElement.style.overflow, document.body.style.overflow];
        document.documentElement.style.overflow = 'hidden';
        document.body.style.overflow = 'hidden';
        var single = items.length < 2;
        prevBtn.hidden = single;
        nextBtn.hidden = single;
        counter.hidden = single;
        show(start);
        requestAnimationFrame(function () { root.classList.add('lbx-on'); });
        closeBtn.focus({ preventScroll: true });
    }

    function close() {
        if (!root || root.hidden) return;
        loadToken++;
        root.classList.remove('lbx-on');
        root.hidden = true;
        img.removeAttribute('src');
        if (savedOverflow) {
            document.documentElement.style.overflow = savedOverflow[0];
            document.body.style.overflow = savedOverflow[1];
            savedOverflow = null;
        }
        var t = trigger;
        trigger = null;
        items = [];
        if (t && document.contains(t)) { try { t.focus({ preventScroll: true }); } catch (e) { t.focus(); } }
    }

    function show(i) {
        var n = items.length;
        index = ((i % n) + n) % n;
        var it = items[index];
        resetZoom();
        var token = ++loadToken;
        root.classList.remove('lbx-loaded', 'lbx-failed');
        root.classList.add('lbx-loading');
        img.dataset.token = String(token);
        img.src = it.src;
        img.alt = it.caption || '';
        if (img.complete && img.naturalWidth) onLoad();
        counter.textContent = (index + 1) + ' / ' + n;
        captionEl.textContent = it.caption || '';
        captionEl.hidden = !it.caption;
        originalLink.href = it.src;
        // Warm the neighbours so next/prev feel instant.
        if (n > 1) {
            [items[(index + 1) % n], items[(index - 1 + n) % n]].forEach(function (p) { var pre = new Image(); pre.src = p.src; });
        }
    }

    function go(step) { if (items.length > 1) show(index + step); }

    function onLoad() {
        if (img.dataset.token !== String(loadToken)) return;
        root.classList.remove('lbx-loading', 'lbx-failed');
        root.classList.add('lbx-loaded');
    }

    function onError() {
        if (!img.getAttribute('src') || img.dataset.token !== String(loadToken)) return;
        root.classList.remove('lbx-loading', 'lbx-loaded');
        root.classList.add('lbx-failed');
    }

    // ---------------------------------------------------------------- zoom / pan
    function clamp(v, lo, hi) { return Math.max(lo, Math.min(hi, v)); }

    function apply(animate) {
        img.classList.toggle('lbx-anim', !!animate);
        img.style.transform = 'translate(' + tx + 'px,' + ty + 'px) scale(' + scale + ')';
        root.classList.toggle('lbx-zoomed', scale > 1.01);
    }

    function resetZoom() { scale = 1; tx = 0; ty = 0; apply(false); }

    function limitPan() {
        var r = stage.getBoundingClientRect();
        var maxX = Math.max(0, (img.offsetWidth * scale - r.width) / 2);
        var maxY = Math.max(0, (img.offsetHeight * scale - r.height) / 2);
        tx = clamp(tx, -maxX, maxX);
        ty = clamp(ty, -maxY, maxY);
    }

    // Zoom so the image point under (clientX, clientY) stays under it.
    function zoomAt(clientX, clientY, newScale, animate) {
        newScale = clamp(newScale, MIN_SCALE, MAX_SCALE);
        var r = stage.getBoundingClientRect();
        var px = clientX - (r.left + r.width / 2);
        var py = clientY - (r.top + r.height / 2);
        tx = px - (px - tx) * newScale / scale;
        ty = py - (py - ty) * newScale / scale;
        scale = newScale;
        if (scale <= 1.01) { scale = 1; tx = 0; ty = 0; }
        limitPan();
        apply(animate);
    }

    function onWheel(e) {
        if (!root.classList.contains('lbx-loaded')) return;
        e.preventDefault();
        zoomAt(e.clientX, e.clientY, scale * Math.exp(-e.deltaY * 0.0015), false);
    }

    // Pointer gestures: 1 pointer = swipe (scale 1) or pan (zoomed); 2 pointers = pinch.
    var pointers = {}, gesture = null, lastTap = 0;

    function pointerList() { return Object.keys(pointers).map(function (k) { return pointers[k]; }); }

    function onPointerDown(e) {
        if (e.pointerType === 'mouse' && e.button !== 0) return;
        pointers[e.pointerId] = { x: e.clientX, y: e.clientY };
        try { stage.setPointerCapture(e.pointerId); } catch (err) { /* ignore */ }
        var list = pointerList();
        if (list.length === 2) {
            var a = list[0], b = list[1];
            gesture = { type: 'pinch', dist: Math.hypot(a.x - b.x, a.y - b.y) || 1, scale: scale, moved: true };
        } else if (list.length === 1) {
            gesture = { type: scale > 1 ? 'pan' : 'swipe', x0: e.clientX, y0: e.clientY, tx0: tx, ty0: ty, moved: false, onImage: e.target === img };
        }
    }

    function onPointerMove(e) {
        if (!pointers[e.pointerId] || !gesture) return;
        pointers[e.pointerId] = { x: e.clientX, y: e.clientY };
        if (gesture.type === 'pinch') {
            var list = pointerList();
            if (list.length < 2) return;
            var a = list[0], b = list[1];
            var d = Math.hypot(a.x - b.x, a.y - b.y);
            zoomAt((a.x + b.x) / 2, (a.y + b.y) / 2, gesture.scale * d / gesture.dist, false);
            return;
        }
        var dx = e.clientX - gesture.x0, dy = e.clientY - gesture.y0;
        if (Math.abs(dx) > 6 || Math.abs(dy) > 6) gesture.moved = true;
        if (!gesture.moved) return;
        if (gesture.type === 'pan') {
            tx = gesture.tx0 + dx;
            ty = gesture.ty0 + dy;
            limitPan();
            apply(false);
        } else if (items.length > 1) {
            // Swipe feedback: drag the image sideways a little.
            img.classList.remove('lbx-anim');
            img.style.transform = 'translate(' + dx * 0.6 + 'px,0)';
        }
    }

    function onPointerUp(e) {
        if (!pointers[e.pointerId]) return;
        delete pointers[e.pointerId];
        var g = gesture;
        if (!g) return;
        if (g.type === 'pinch') {
            // Keep pinch state until every finger lifts; the remaining finger then pans.
            if (pointerList().length === 0) { gesture = null; if (scale <= 1.01) resetZoom(); }
            else { var p = pointerList()[0]; gesture = { type: 'pan', x0: p.x, y0: p.y, tx0: tx, ty0: ty, moved: true }; }
            return;
        }
        gesture = null;
        var dx = e.clientX - g.x0, dy = e.clientY - g.y0;

        if (g.type === 'swipe' && g.moved) {
            apply(true);
            if (items.length > 1 && Math.abs(dx) > 50 && Math.abs(dx) > Math.abs(dy) * 1.2) {
                // LTR: swipe left (dx < 0) = next. RTL mirrors it: swipe right = next.
                var forward = isRtl() ? dx > 0 : dx < 0;
                go(forward ? 1 : -1);
            } else if (Math.abs(dy) > 90 && Math.abs(dy) > Math.abs(dx) * 1.5 && e.pointerType !== 'mouse') {
                close(); // swipe down/up to dismiss on touch
            }
            return;
        }
        if (g.moved) return;

        // A tap/click without movement.
        if (!g.onImage) { close(); return; }
        if (!root.classList.contains('lbx-loaded')) return;
        if (e.pointerType === 'mouse') {
            if (scale > 1) zoomAt(e.clientX, e.clientY, 1, true);
            else zoomAt(e.clientX, e.clientY, CLICK_SCALE, true);
        } else {
            var now = Date.now();
            if (now - lastTap < 320) {
                lastTap = 0;
                zoomAt(e.clientX, e.clientY, scale > 1 ? 1 : CLICK_SCALE, true);
            } else {
                lastTap = now;
            }
        }
    }

    function onPointerCancel(e) {
        delete pointers[e.pointerId];
        if (pointerList().length === 0) { gesture = null; if (scale <= 1.01) resetZoom(); }
    }

    // ---------------------------------------------------------------- keyboard
    window.addEventListener('keydown', function (e) {
        if (!root || root.hidden) return;
        var handled = true;
        var rtl = isRtl();
        switch (e.key) {
            case 'Escape': close(); break;
            case 'ArrowLeft': go(rtl ? 1 : -1); break;
            case 'ArrowRight': go(rtl ? -1 : 1); break;
            case '+': case '=': zoomCenter(scale * 1.5); break;
            case '-': zoomCenter(scale / 1.5); break;
            case 'Tab': trapFocus(e); break;
            default: handled = false;
        }
        // Capture phase on window: page handlers (e.g. the exam's Escape/Alt+arrow keys) never see these.
        e.stopPropagation();
        if (handled && e.key !== 'Tab') e.preventDefault();
    }, true);

    function zoomCenter(s) {
        var r = stage.getBoundingClientRect();
        zoomAt(r.left + r.width / 2, r.top + r.height / 2, s, true);
    }

    function trapFocus(e) {
        var f = Array.prototype.filter.call(root.querySelectorAll('button, a[href]'), function (el) { return !el.hidden && el.offsetParent !== null; });
        if (!f.length) return;
        var first = f[0], last = f[f.length - 1];
        if (e.shiftKey && document.activeElement === first) { e.preventDefault(); last.focus(); }
        else if (!e.shiftKey && document.activeElement === last) { e.preventDefault(); first.focus(); }
        else if (!root.contains(document.activeElement)) { e.preventDefault(); first.focus(); }
    }

    // ---------------------------------------------------------------- triggers (delegated, so JS-rendered thumbnails work too)
    function openFrom(el) {
        var group = el.getAttribute('data-lightbox-group');
        var els = group
            ? Array.prototype.filter.call(document.querySelectorAll('[data-lightbox]'), function (x) {
                return x.getAttribute('data-lightbox-group') === group && isImageTrigger(x);
            })
            : [el];
        if (els.indexOf(el) < 0) els = [el];
        var list = els.map(function (x) { return { src: fullSrc(x), caption: captionOf(x) }; });
        open(list, els.indexOf(el), el);
    }

    document.addEventListener('click', function (e) {
        if (e.defaultPrevented || e.button !== 0 || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey) return;
        var el = e.target.closest && e.target.closest('[data-lightbox]');
        if (!el || (root && root.contains(el)) || !isImageTrigger(el)) return;
        e.preventDefault();
        openFrom(el);
    });

    document.addEventListener('keydown', function (e) {
        if (e.key !== 'Enter' && e.key !== ' ') return;
        var el = e.target;
        if (!el || !el.hasAttribute || !el.hasAttribute('data-lightbox') || el.tagName === 'A' || el.tagName === 'BUTTON') return;
        if (!isImageTrigger(el)) return;
        e.preventDefault();
        openFrom(el);
    });

    window.Lightbox = { close: close };
})();
