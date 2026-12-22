import { get, post } from './api.js';
import { confirmRemove } from './confirm.js';

const panels = [...document.querySelectorAll('[data-side]')];
const dialog = document.querySelector('#connection-dialog');
const form = dialog.querySelector('form');

let connections = [];
let editing = { id: null, side: null, tab: 'form' };

const part = (root, role) => root.querySelector(`[data-role="${role}"]`);
const storageKey = panel => `panda.${panel.dataset.side}`;
const selectedId = panel => Number(part(panel, 'select').value) || null;

function show(root, text, kind = '') {
    const message = part(root, 'message');
    message.textContent = text;
    message.className = `message ${kind}`;
    message.hidden = !text;
}

const showResult = (root, result) =>
    show(root, result.message, !result.ok ? 'error' : result.warning ? 'warning' : 'ok');

/* ---------- panels ---------- */

function enableButtons(panel) {
    for (const action of ['edit', 'remove', 'test'])
        panel.querySelector(`[data-action="${action}"]`).disabled = !selectedId(panel);
    document.dispatchEvent(new Event('connections-changed'));
}

async function load() {
    connections = await get('/Connections/List');
    for (const panel of panels) {
        const select = part(panel, 'select');
        const remembered = localStorage.getItem(storageKey(panel));
        const empty = connections.length ? 'Choose a connection' : 'No saved connections';
        select.replaceChildren(
            new Option(empty, ''),
            ...connections.map(c => new Option(`${c.name} (${c.target})`, c.id)));
        select.value = connections.some(c => String(c.id) === remembered) ? remembered : '';
        select.disabled = !connections.length;
        enableButtons(panel);
    }
}

function select(panel, id) {
    part(panel, 'select').value = id ?? '';
    localStorage.setItem(storageKey(panel), id ?? '');
    show(panel, '');
    enableButtons(panel);
}

async function test(panel) {
    const id = selectedId(panel);
    show(panel, 'Testing…');
    const result = await post('/Connections/Test', { id });
    if (selectedId(panel) === id) showResult(panel, result);
}

async function remove(panel) {
    const id = selectedId(panel);
    const { name } = connections.find(c => c.id === id);
    if (!await confirmRemove(`Remove the connection "${name}"?`)) return;
    await post(`/Connections/Delete?id=${id}`);
    await load();
    panels.forEach(p => show(p, ''));
}

/* ---------- dialog ---------- */

const read = () => ({
    id: editing.id,
    mode: editing.tab,
    name: form.elements.name.value,
    connectionString: form.elements.connectionString.value,
    server: form.elements.server.value,
    database: form.elements.database.value,
    authentication: form.elements.authentication.value,
    user: form.elements.user.value,
    password: form.elements.password.value,
    encrypt: form.elements.encrypt.checked,
    trustServerCertificate: form.elements.trustServerCertificate.checked
});

function fill(fields) {
    for (const key of ['connectionString', 'server', 'database', 'authentication', 'user', 'password'])
        form.elements[key].value = fields[key] ?? '';
    form.elements.encrypt.checked = fields.encrypt;
    form.elements.trustServerCertificate.checked = fields.trustServerCertificate;
    showSqlFields();
}

function showSqlFields() {
    const windows = form.elements.authentication.value === 'windows';
    form.querySelectorAll('[data-sql]').forEach(field => field.hidden = windows);
}

function showTab(tab) {
    editing.tab = tab;
    form.querySelectorAll('[data-view]').forEach(view => view.hidden = view.dataset.view !== tab);
    form.querySelectorAll('[data-tab]').forEach(button => {
        button.classList.toggle('active', button.dataset.tab === tab);
        button.setAttribute('aria-pressed', button.dataset.tab === tab);
    });
}

async function switchTab(tab) {
    if (tab === editing.tab) return;
    const fields = await post('/Connections/Convert', read());
    if (tab === 'form' && !fields.formSupported) {
        show(form, 'The form supports only Windows and SQL logins. Edit this one as text.', 'warning');
        return;
    }
    fill(fields);
    showTab(tab);
    show(form, '');
}

async function open(panel, id) {
    const fields = id
        ? await get(`/Connections/Details?id=${id}`)
        : { authentication: 'sql', encrypt: true, trustServerCertificate: false, formSupported: true };

    editing = { id, side: panel, tab: 'form' };
    form.reset();
    fill(fields);
    form.elements.name.value = fields.name ?? '';
    form.elements.password.placeholder = id ? 'unchanged' : '';
    showTab(fields.formSupported ? 'form' : 'paste');
    show(form, '');
    dialog.showModal();
}

async function testInput() {
    show(form, 'Testing…');
    showResult(form, await post('/Connections/Test', read()));
}

async function save() {
    const { id } = await post('/Connections/Save', read());
    dialog.close();
    localStorage.setItem(storageKey(editing.side), id);
    await load();
    panels.forEach(panel => show(panel, ''));
}

/* ---------- events ---------- */

// Shows a failure next to whatever caused it.
const guard = (root, work) => async () => {
    try { await work(); }
    catch (error) { show(root, error.message, 'error'); }
};

for (const panel of panels) {
    const actions = {
        add: () => open(panel, null),
        edit: () => open(panel, selectedId(panel)),
        remove: () => remove(panel),
        test: () => test(panel)
    };
    for (const [name, work] of Object.entries(actions))
        panel.querySelector(`[data-action="${name}"]`).addEventListener('click', guard(panel, work));
    part(panel, 'select').addEventListener('change', () => select(panel, selectedId(panel)));
}

form.querySelectorAll('[data-tab]').forEach(button =>
    button.addEventListener('click', guard(form, () => switchTab(button.dataset.tab))));
form.querySelector('[data-action="test"]').addEventListener('click', guard(form, testInput));
form.querySelector('[data-action="close"]').addEventListener('click', () => dialog.close());
form.elements.authentication.addEventListener('change', showSqlFields);
form.addEventListener('submit', event => {
    event.preventDefault();
    guard(form, save)();
});

load().catch(error => panels.forEach(panel => show(panel, error.message, 'error')));
