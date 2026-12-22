import { get, getHtml } from './api.js';
import { openExport } from './export.js';

const list = document.querySelector('#items');
const diff = document.querySelector('#diff');
const title = document.querySelector('#diff-title');
const search = document.querySelector('#search');
const tickAll = document.querySelector('#tick-all');
const exportButton = document.querySelector('#export');
const filters = [...document.querySelectorAll('[data-status]')];
const tabs = [...document.querySelectorAll('[data-kind]')];

const statuses = {
    identical: { label: 'Identical', icon: 'bi-check-circle', css: 'identical' },
    alphaOnly: { label: 'Only in Alpha', text: 'α', css: 'alpha' },
    betaOnly: { label: 'Only in Beta', text: 'β', css: 'beta' },
    different: { label: 'Different', icon: 'bi-exclude', css: 'different' },
    notCompared: { label: 'Not compared', icon: 'bi-slash-circle', css: 'skipped' }
};

let items = [];
let activeStatus = null;
let selected = null;
let activeKind = 'procedure';
let comparisonId = null;
let visible = [];
const ticked = new Set();

/** What the export button would take: the ticked items, or else the one on screen. */
function exportIds() {
    if (ticked.size) return [...ticked];
    const shown = items.find(item => item.id === selected);
    return shown ? [shown.id] : [];
}

function updateExport() {
    const on = visible.filter(item => ticked.has(item.id)).length;
    tickAll.disabled = !visible.length;
    tickAll.checked = on > 0 && on === visible.length;
    tickAll.indeterminate = on > 0 && on < visible.length;
    exportButton.disabled = !exportIds().length;
}

function element(tag, className, text = '') {
    const node = document.createElement(tag);
    node.className = className;
    node.textContent = text;
    return node;
}

const nameOf = item => `${item.schemaName}.${item.objectName}`;

function row(item) {
    const status = statuses[item.status];
    const button = element('button', `item${item.id === selected ? ' active' : ''}`);
    button.type = 'button';
    button.title = item.note ? `${status.label}: ${item.note}` : status.label;

    const mark = element('span', `status ${status.css}`, status.text);
    if (status.icon) mark.append(element('i', `bi ${status.icon}`));
    mark.setAttribute('aria-label', status.label);

    button.append(mark, element('span', 'name', nameOf(item)));
    if (item.kind === 'data' && item.status === 'different')
        button.append(element('span', 'counts',
            `≠${item.differentRows} α${item.alphaOnlyRows} β${item.betaOnlyRows}`));
    button.addEventListener('click', () => open(item, button));

    const box = document.createElement('input');
    box.type = 'checkbox';
    box.checked = ticked.has(item.id);
    box.setAttribute('aria-label', `Tick ${nameOf(item)} for export`);
    box.addEventListener('change', () => {
        if (box.checked) ticked.add(item.id); else ticked.delete(item.id);
        updateExport();
    });

    const line = element('div', 'item-line');
    line.append(box, button);
    return line;
}

function render() {
    const text = search.value.trim().toLowerCase();
    const ofKind = items.filter(item => item.kind === activeKind);
    visible = ofKind.filter(item =>
        (!activeStatus || item.status === activeStatus) && nameOf(item).toLowerCase().includes(text));

    for (const filter of filters) {
        filter.querySelector('span').textContent = ofKind.filter(i => i.status === filter.dataset.status).length;
        filter.setAttribute('aria-pressed', filter.dataset.status === activeStatus);
        filter.disabled = !ofKind.length;
    }
    search.disabled = !ofKind.length;

    for (const tab of tabs) {
        const active = tab.dataset.kind === activeKind;
        tab.classList.toggle('active', active);
        tab.setAttribute('aria-pressed', active);
    }

    list.replaceChildren(...(visible.length
        ? visible.map(row)
        : [element('p', 'empty', ofKind.length ? 'Nothing matches.' : 'No results yet.')]));
    updateExport();
}

let request = 0;

// Differences of one item; rows and page apply to data only.
async function show(id, rows = '', page = 1) {
    const current = ++request;
    try {
        const html = await getHtml(`/Comparisons/Diff?id=${id}&page=${page}${rows ? `&rows=${rows}` : ''}`);
        if (current !== request) return; // something else was asked for meanwhile
        diff.innerHTML = html;           // rendered and encoded by Razor
        diff.scrollTop = 0;
    } catch (error) {
        if (current === request) diff.replaceChildren(element('p', 'message error', error.message));
    }
}

function open(item, button) {
    selected = item.id;
    list.querySelector('.item.active')?.classList.remove('active');
    button.classList.add('active');
    title.textContent = `${nameOf(item)} · ${statuses[item.status].label}`;
    updateExport();
    show(item.id);
}

diff.addEventListener('click', event => {
    const button = event.target.closest('[data-rows], [data-page]');
    if (!button) return;
    const filter = diff.querySelector('[data-rows][aria-pressed="true"]')?.dataset.rows ?? '';
    if (button.dataset.page) show(selected, filter, button.dataset.page);
    else show(selected, button.dataset.rows);
});

export function clear() {
    items = [];
    ticked.clear();
    comparisonId = null;
    selected = null;
    request++; // drop any answer still on its way
    activeStatus = null;
    search.value = '';
    title.textContent = 'Differences';
    diff.replaceChildren(element('p', 'empty', 'Select an item to see its differences.'));
    render();
}

export async function load(id) {
    const result = await get(`/Comparisons/Result?id=${id}`);
    clear();
    comparisonId = id;
    items = result.items;
    // Stay on the current tab unless only the other one has results.
    if (items.length && !items.some(item => item.kind === activeKind)) activeKind = items[0].kind;
    render();
    return result;
}

for (const filter of filters) {
    filter.addEventListener('click', () => {
        activeStatus = activeStatus === filter.dataset.status ? null : filter.dataset.status;
        render();
    });
}
search.addEventListener('input', render);
for (const tab of tabs) {
    tab.addEventListener('click', () => {
        activeKind = tab.dataset.kind;
        render();
    });
}

tickAll.addEventListener('change', () => {
    for (const item of visible)
        if (tickAll.checked) ticked.add(item.id); else ticked.delete(item.id);
    render();
});

exportButton.addEventListener('click', () => {
    const chosen = exportIds();
    // Start on Beta when nothing chosen exists in Alpha.
    const picked = items.filter(item => chosen.includes(item.id));
    const betaOnly = picked.every(item => item.status === 'betaOnly');
    openExport(comparisonId, chosen, betaOnly ? 'beta' : 'alpha', picked.some(item => item.kind === 'data'));
});
