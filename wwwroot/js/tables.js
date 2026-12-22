// Which tables the data comparison leaves out.
import { get } from './api.js';

const dialog = document.querySelector('#tables-dialog');
const list = dialog.querySelector('.table-list');
const search = dialog.querySelector('.search');

let excluded = new Set();
let pair = '';

export const excludedTables = () => [...excluded];

/** The choice belongs to one pair of connections. */
export function usePair(alphaId, betaId) {
    const next = `${alphaId}:${betaId}`;
    if (next !== pair) excluded = new Set();
    pair = next;
}

function note(text, kind = 'empty') {
    const p = document.createElement('p');
    p.className = kind;
    p.textContent = text;
    list.replaceChildren(p);
}

function option(name) {
    const label = document.createElement('label');
    const box = document.createElement('input');
    box.type = 'checkbox';
    box.value = name;
    box.checked = !excluded.has(name);
    label.append(box, name);
    return label;
}

export async function choose(alphaId, betaId) {
    usePair(alphaId, betaId);
    search.value = '';
    note('Reading tables…');
    dialog.showModal();
    try {
        const names = await get(`/Comparisons/Tables?alphaId=${alphaId}&betaId=${betaId}`);
        if (names.length) list.replaceChildren(...names.map(option));
        else note('No table is in both databases.');
    } catch (error) {
        note(error.message, 'message error');
    }
}

const shown = () => [...list.querySelectorAll('label:not([hidden]) input')];

search.addEventListener('input', () => {
    const text = search.value.trim().toLowerCase();
    for (const label of list.querySelectorAll('label'))
        label.hidden = !label.textContent.toLowerCase().includes(text);
});

const actions = {
    all: () => shown().forEach(box => box.checked = true),
    none: () => shown().forEach(box => box.checked = false),
    apply: () => {
        const boxes = [...list.querySelectorAll('input')];
        if (boxes.length) excluded = new Set(boxes.filter(box => !box.checked).map(box => box.value));
        dialog.close();
    },
    close: () => dialog.close()
};
for (const [name, work] of Object.entries(actions))
    dialog.querySelector(`[data-action="${name}"]`).addEventListener('click', work);
