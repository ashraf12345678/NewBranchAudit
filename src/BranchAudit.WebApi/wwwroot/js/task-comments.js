// Real-time task comments (2026-09-27) — loaded only by Views/Tasks/Details.cshtml.
//  - Joins the task's conversation group on the SignalR hub (the server checks the user is a
//    participant) and appends every comment the server broadcasts ("commentAdded").
//  - Posts new comments with fetch (X-Requested-With: fetch → JSON), so the page doesn't reload;
//    Enter sends, Shift+Enter adds a line;
//    the author's own comment arrives through the same broadcast, so there's one code path.
//  - After a reconnect it reloads the thread HTML (Tasks/CommentsThread) so nothing is missed.
// New messages use the SAME markup as Views/Tasks/_TaskComments.cshtml — keep the two in sync.
// All user text is set with textContent (never innerHTML), so comments can't inject markup.
(function () {
    var root = document.getElementById('comments');
    if (!root || !window.signalR) return;

    var taskId = parseInt(root.dataset.taskId, 10);
    var me = root.dataset.userId;
    var thread = document.getElementById('comments-thread');
    var form = document.getElementById('comment-form');
    var textarea = form.querySelector('textarea[name="body"]');
    var submit = form.querySelector('button[type="submit"]');
    var errorEl = document.getElementById('comment-error');

    // 2026-09-27: UI strings follow <html lang> (Localization/UiLanguage) — Arabic default.
    var en = document.documentElement.lang === 'en';
    var t = {
        you: en ? 'You' : 'أنت',
        live: en ? 'Live — comments appear instantly' : 'مباشر — التعليقات بتظهر فورًا',
        connecting: en ? 'Connecting…' : 'جاري الاتصال…',
        offline: en ? 'Offline — comments will appear after a refresh' : 'غير متصل — التعليقات هتظهر بعد التحديث',
        error: en ? 'Something went wrong, please try again.' : 'حصل خطأ، جرّب تاني.'
    };
    var live = document.getElementById('comments-live');

    var seen = new Set();
    function collectSeen() {
        seen = new Set(Array.prototype.map.call(thread.querySelectorAll('[data-comment-id]'), function (e) { return e.dataset.commentId; }));
    }
    collectSeen();

    function el(tag, className, text) {
        var e = document.createElement(tag);
        if (className) e.className = className;
        if (text != null) e.textContent = text;
        return e;
    }

    function systemNode(c) {
        var row = el('div', 'flex items-center justify-center gap-2 text-[11px] text-[rgb(var(--rgb-text-faint))]');
        row.title = c.createdAtText;
        row.appendChild(el('span', 'h-px flex-1 bg-[rgb(var(--rgb-border))]'));
        var label = el('span', 'inline-flex items-center gap-1 font-semibold text-[rgb(var(--rgb-accent-text))]');
        var icon = el('i', 'w-3.5 h-3.5'); icon.setAttribute('data-lucide', 'check-circle-2');
        label.appendChild(icon);
        label.appendChild(document.createTextNode(c.authorName + ' ' + c.body));
        row.appendChild(label);
        row.appendChild(el('span', null, '· ' + c.timeAgo));
        row.appendChild(el('span', 'h-px flex-1 bg-[rgb(var(--rgb-border))]'));
        return row;
    }

    function bubbleNode(c) {
        var mine = c.authorUserId === me;
        var row = el('div', 'flex ' + (mine ? 'justify-start' : 'justify-end'));
        var bubble = el('div', 'max-w-[85%] rounded-2xl px-4 py-2.5 border ' + (mine
            ? 'bg-[rgb(var(--rgb-accent-600)/15%)] border-[rgb(var(--rgb-accent)/30%)]'
            : 'bg-[rgb(var(--rgb-surface-2))] border-[rgb(var(--rgb-border))]'));
        var head = el('div', 'flex items-center gap-2 text-[11px]');
        head.appendChild(el('span', 'font-bold text-[rgb(var(--rgb-text-heading))]', mine ? t.you : c.authorName));
        if (c.authorTag) {
            head.appendChild(el('span', 'px-1.5 py-0.5 rounded-md bg-[rgb(var(--rgb-surface-3))] text-[rgb(var(--rgb-text-secondary))] text-[10px] font-semibold', c.authorTag));
        }
        var time = el('span', 'text-[rgb(var(--rgb-text-faint))]', c.timeAgo);
        time.title = c.createdAtText;
        head.appendChild(time);
        bubble.appendChild(head);
        bubble.appendChild(el('p', 'text-sm text-[rgb(var(--rgb-text-primary))] mt-1 whitespace-pre-line break-words', c.body));
        row.appendChild(bubble);
        return row;
    }

    function append(c) {
        var key = String(c.id);
        if (seen.has(key)) return;           // already shown (e.g. after a re-sync)
        seen.add(key);

        var list = thread.querySelector('[data-comment-list]');
        if (!list) {
            list = el('div', 'space-y-3');
            list.setAttribute('data-comment-list', '');
            var empty = thread.querySelector('[data-comments-empty]');
            if (empty) empty.replaceWith(list); else thread.appendChild(list);
        }
        var node = c.isSystem ? systemNode(c) : bubbleNode(c);
        node.setAttribute('data-comment-id', key);
        list.appendChild(node);

        if (!c.isSystem) {
            var count = thread.querySelector('[data-comment-count]');
            if (count) count.textContent = String(parseInt(count.textContent || '0', 10) + 1);
        }
        if (window.lucide) lucide.createIcons();
        node.scrollIntoView({ block: 'nearest', behavior: 'smooth' });
    }

    function setLive(state) {
        var dot = live.querySelector('span');
        var text = live.querySelectorAll('span')[1];
        var map = {
            on: ['bg-emerald-500', t.live],
            connecting: ['bg-amber-400', t.connecting],
            off: ['bg-slate-400', t.offline]
        };
        dot.className = 'w-2 h-2 rounded-full ' + map[state][0];
        text.textContent = map[state][1];
    }

    function resync() {
        return fetch(root.dataset.threadUrl, { headers: { 'X-Requested-With': 'fetch' } })
            .then(function (r) { return r.ok ? r.text() : Promise.reject(r.status); })
            .then(function (html) {
                thread.innerHTML = html;           // server-rendered partial (already HTML-encoded)
                collectSeen();
                if (window.lucide) lucide.createIcons();
            })
            .catch(function () { /* keep what we have */ });
    }

    var connection = new signalR.HubConnectionBuilder()
        .withUrl(root.dataset.hubUrl)
        .withAutomaticReconnect()
        .build();

    connection.on('commentAdded', append);

    function join() {
        return connection.invoke('JoinTask', taskId).then(function (ok) { setLive(ok ? 'on' : 'off'); });
    }

    connection.onreconnecting(function () { setLive('connecting'); });
    connection.onreconnected(function () { join().then(resync); });
    connection.onclose(function () { setLive('off'); });

    function start() {
        setLive('connecting');
        connection.start()
            .then(join)
            .catch(function () { setLive('off'); setTimeout(start, 5000); });
    }
    start();

    function send() {
        var body = textarea.value.trim();
        if (!body || submit.disabled) return;   // nothing to send, or a send is already in flight (Enter held / pressed twice)
        submit.disabled = true;
        errorEl.classList.add('hidden');
        fetch(form.action, { method: 'POST', body: new FormData(form), headers: { 'X-Requested-With': 'fetch' } })
            .then(function (r) {
                if (r.ok) {
                    textarea.value = '';
                    // Not connected live? Pull the thread so the sender still sees their comment.
                    if (connection.state !== signalR.HubConnectionState.Connected) resync();
                    return;
                }
                return r.json().then(function (j) { throw new Error(j.error || t.error); },
                                     function () { throw new Error(t.error); });
            })
            .catch(function (e) { errorEl.textContent = e.message; errorEl.classList.remove('hidden'); })
            .finally(function () { submit.disabled = false; textarea.focus(); });
    }

    form.addEventListener('submit', function (e) { e.preventDefault(); send(); });
    // Enter sends; Shift+Enter inserts a new line. Ignored while an IME is composing text.
    textarea.addEventListener('keydown', function (e) {
        if (e.key === 'Enter' && !e.shiftKey && !e.isComposing) { e.preventDefault(); send(); }
    });
})();
