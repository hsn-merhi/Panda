// The history panel. What opening, running again and deleting mean is decided by the caller.
import { get, post } from './api.js';
import { confirmRemove } from './confirm.js';

const dialog = document.querySelector('#history-dialog');
const list = dialog.querySelector('.history-list');
const message = dialog.querySelector('[data-role="message"]');

export const entries = () => get('/Comparisons/History');

export const when = runUtc => new Date(runUtc).toLocaleString();

function element(tag, className, text = '') {
    const node = document.createElement(tag);
    node.className = className;
    node.textContent = text;
    return node;
}

function report(error) {
    message.textContent = error.message;
    message.hidden = false;
}

function button(icon, label, work) {
    const node = element('button', 'icon-btn');
    node.type = 'button';
    node.title = label;
    node.setAttribute('aria-label', label);
    node.append(element('i', `bi ${icon}`));
    node.addEventListener('click', async () => {
        message.hidden = true;
        try { await work(); }
        catch (error) { report(error); }
    });
    return node;
}

function counts(entry) {
    const line = element('span', 'history-counts');
    const parts = [
        ['identical', '=', entry.identical, 'Identical'],
        ['alpha', 'α', entry.alphaOnly, 'Only in Alpha'],
        ['beta', 'β', entry.betaOnly, 'Only in Beta'],
        ['different', '≠', entry.different, 'Different'],
        ['skipped', '∅', entry.notCompared, 'Not compared']
    ];
    for (const [css, mark, count, label] of parts) {
        const part = element('span', `status ${css}`, `${mark}${count}`);
        part.title = label;
        line.append(part);
    }
    if (entry.state !== 'completed') line.append(element('span', 'status different', entry.state));
    return line;
}

function row(entry, handlers) {
    const text = element('div', 'history-text');
    text.append(
        element('strong', '', when(entry.runUtc)),
        element('span', '', `α ${entry.alphaLabel}`),
        element('span', '', `β ${entry.betaLabel}`),
        counts(entry));

    const node = element('div', 'history-row');
    node.append(
        text,
        button('bi-folder2-open', 'Open', async () => {
            await handlers.open(entry.id);
            dialog.close();
        }),
        button('bi-arrow-repeat', 'Run again', async () => {
            await handlers.runAgain(entry.id);
            dialog.close();
        }),
        button('bi-trash', 'Delete', async () => {
            if (!await confirmRemove('Delete this comparison and its saved rows?')) return;
            await post(`/Comparisons/Delete?id=${entry.id}`);
            await handlers.deleted(entry.id);
            await fill(handlers);
        }));
    return node;
}

async function fill(handlers) {
    const found = await entries();
    list.replaceChildren(...(found.length
        ? found.map(entry => row(entry, handlers))
        : [element('p', 'empty', 'No comparisons yet.')]));
}

export function setUp(handlers) {
    const open = document.querySelector('#history');
    open.addEventListener('click', async () => {
        message.hidden = true;
        list.replaceChildren();
        dialog.showModal();
        try { await fill(handlers); }
        catch (error) { report(error); }
    });
    dialog.querySelector('[data-action="close"]').addEventListener('click', () => dialog.close());
    open.disabled = false;
}
