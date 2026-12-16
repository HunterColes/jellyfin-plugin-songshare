/* Song Share: adds "Copy song link" to the three-dots menu of a song in Jellyfin's web interface. */
(() => {
    'use strict';

    // The song is read the moment its menu is asked for: Jellyfin opens the menu only after a network
    // request, and the page can move on in between. One pick serves one menu.
    const OPENERS = '[data-action="menu"], .btnToggleContextMenu, .btnMoreCommands';
    let pick = null;

    const songOf = element => {
        if (!element) return null;
        return (element.dataset.type || element.dataset.itemtype) === 'Audio' ? element.dataset.id : null;
    };

    /** The id of the song a menu opened from this element belongs to: a value, or a promise of one. */
    function songAt(element) {
        const row = element.closest('[data-id][data-type]');
        if (row) return songOf(row);

        // The player's own heart button carries the id of the song this tab is playing.
        if (element.closest('.nowPlayingBar')) return songOf(document.querySelector('.nowPlayingBar [data-id][data-itemtype]'));
        if (element.closest('.btnToggleContextMenu')) return songOf(document.querySelector('.nowPlayingPageUserDataButtons [data-id][data-itemtype]'));

        const id = element.closest('.btnMoreCommands') && new URLSearchParams(location.hash.split('?')[1]).get('id');
        const api = window.ApiClient;
        return id && api ? api.getItem(api.getCurrentUserId(), id).then(item => (item.Type === 'Audio' ? id : null)) : null;
    }

    const remember = element => {
        pick = { song: Promise.resolve(songAt(element)).catch(() => null), at: Date.now() };
    };
    document.addEventListener('click', event => {
        const opener = event.target instanceof Element && event.target.closest(OPENERS);
        if (opener) remember(opener);
    }, true);
    document.addEventListener('contextmenu', event => {
        if (event.target instanceof Element && !event.target.closest('.actionSheet')) remember(event.target);
    }, true);

    function toast(text) {
        const box = document.createElement('div');
        box.className = 'toast';
        box.setAttribute('role', 'status');
        box.textContent = text;
        let container = document.querySelector('.toastContainer');
        if (!container) {
            container = document.createElement('div');
            container.className = 'toastContainer';
            document.body.append(container);
        }
        container.append(box);
        setTimeout(() => box.classList.add('toastVisible'), 50);
        setTimeout(() => box.remove(), 4500);
    }

    function copyByHand(text) {
        const area = document.createElement('textarea');
        area.value = text;
        document.body.append(area);
        area.select();
        const ok = document.execCommand('copy');
        area.remove();
        if (!ok) window.prompt('Copy this link', text);
    }

    /** Safari only allows a copy that starts inside the click, so it gets the promise, not the text. */
    async function copy(promise) {
        if (navigator.clipboard && window.ClipboardItem) {
            try {
                const blob = promise.then(text => new Blob([text], { type: 'text/plain' }));
                await navigator.clipboard.write([new ClipboardItem({ 'text/plain': blob })]);
                return;
            } catch { /* fall through to the older way */ }
        }
        copyByHand(await promise);
    }

    const duration = minutes => {
        const [n, unit] = minutes % 1440 === 0 ? [minutes / 1440, 'day'] : minutes % 60 === 0 ? [minutes / 60, 'hour'] : [minutes, 'minute'];
        return `${n} ${unit}${n === 1 ? '' : 's'}`;
    };

    async function share(id) {
        const api = window.ApiClient;
        const request = api.ajax({ type: 'POST', url: api.getUrl(`SongShare/Shares/${id}`), dataType: 'json' });
        try {
            await copy(request.then(made => api.getUrl(made.Path)));
            const made = await request;
            toast(`Link to "${made.Title}" copied. It works for ${duration(made.Minutes)}.`);
        } catch (error) {
            toast({ 415: 'Browsers cannot play this file format.', 429: 'Too many active links. Wait for some to expire.' }[error?.status]
                || 'Could not make a song link.');
        }
    }

    async function addButton(sheet) {
        const list = sheet.querySelector('.actionSheetScroller');
        const model = sheet.querySelector('.actionSheetMenuItem[data-id="copy-stream"]') || sheet.querySelector('.actionSheetMenuItem[data-id="download"]');
        if (!list || !model) return; // not an item menu, or the user may not download

        const asked = pick;
        pick = null;
        if (!asked || Date.now() - asked.at > 30000) return;

        const id = await asked.song;
        if (!id || !sheet.isConnected || sheet.querySelector('[data-id="songshare"]')) return;

        const button = model.cloneNode(true);
        button.dataset.id = 'songshare';
        button.querySelector('.actionSheetItemText').textContent = 'Copy song link';
        const icon = button.querySelector('.actionsheetMenuItemIcon');
        if (icon) icon.className = 'actionsheetMenuItemIcon listItemIcon listItemIcon-transparent material-icons link';
        button.addEventListener('click', () => share(id));
        model.before(button);

        const over = sheet.getBoundingClientRect().bottom - window.innerHeight + 10;
        if (over > 0 && sheet.style.top) sheet.style.top = `${Math.max(10, parseFloat(sheet.style.top) - over)}px`;
    }

    new MutationObserver(changes => {
        for (const change of changes) {
            for (const node of change.addedNodes) {
                if (!(node instanceof Element)) continue;
                const sheet = node.matches('.actionSheet') ? node : node.querySelector('.actionSheet');
                if (sheet) addButton(sheet);
            }
        }
    }).observe(document.body, { childList: true, subtree: true });
})();
