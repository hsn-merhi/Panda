import { get, post } from './api.js';
import * as results from './results.js';
import * as history from './history.js';
import { choose, excludedTables, usePair } from './tables.js';

const run = document.querySelector('#run');
const cancel = document.querySelector('#cancel');
const progress = document.querySelector('#progress');
const procedures = document.querySelector('#procedures');
const structure = document.querySelector('#structure');
const data = document.querySelector('#data');
const chooseTables = document.querySelector('#choose-tables');
const ignoreWhitespace = document.querySelector('#ignore-whitespace');

let running = false;

const connectionId = side => Number(document.querySelector(`[data-side="${side}"] select`).value) || null;

function show(text, kind = '') {
    progress.textContent = text;
    progress.title = text;
    progress.className = `message ${kind}`;
}

function update() {
    usePair(connectionId('Alpha'), connectionId('Beta'));
    chooseTables.disabled = running || !data.checked || !connectionId('Alpha') || !connectionId('Beta');
    run.disabled = running || !(procedures.checked || structure.checked || data.checked) || !connectionId('Alpha') || !connectionId('Beta');
    cancel.disabled = !running;
}

let shownId = null;

async function display(id, error) {
    const result = await results.load(id);
    shownId = id;
    const about = `${result.alphaLabel} ↔ ${result.betaLabel} · ${history.when(result.runUtc)}`;

    if (result.state === 'failed') show(`${error ?? 'This comparison failed.'} · ${about}`, 'error');
    else if (result.state === 'cancelled') show(`Cancelled, partial result · ${about}`, 'warning');
    else show(`Completed · ${about}`, 'ok');
}

async function finished(status) {
    if (status.comparisonId) await display(status.comparisonId, status.error);
}

// On launch: the newest saved comparison, with its error if it failed just now.
async function showLast(status) {
    const [last] = await history.entries();
    if (last) await display(last.id, last.id === status?.comparisonId ? status.error : null);
}

async function watch() {
    running = true;
    update();
    for (;;) {
        try {
            const status = await get('/Comparisons/Status');
            if (!status.running) {
                running = false;
                update();
                await finished(status);
                return;
            }
            show(status.total ? `${status.current} · ${status.done} of ${status.total}` : status.current);
        } catch (error) {
            show(error.message, 'error');
            if (!running) return;
        }
        await new Promise(resolve => setTimeout(resolve, 1000));
    }
}

// Starts a comparison and follows it. A refusal is thrown to the caller.
async function start(url, body) {
    running = true;
    update();
    try {
        await post(url, body);
    } catch (error) {
        running = false;
        update();
        throw error;
    }
    results.clear();
    shownId = null;
    show('Starting…');
    watch().catch(error => show(error.message, 'error'));
}

run.addEventListener('click', () =>
    start('/Comparisons/Run', {
        alphaId: connectionId('Alpha'),
        betaId: connectionId('Beta'),
        procedures: procedures.checked,
        tables: structure.checked,
        data: data.checked,
        excludedTables: excludedTables(),
        ignoreWhitespaceComments: ignoreWhitespace.checked
    }).catch(error => show(error.message, 'error')));

history.setUp({
    open: id => display(id),
    runAgain: id => {
        const chosen = new URLSearchParams({ id });
        if (connectionId('Alpha')) chosen.set('alphaId', connectionId('Alpha'));
        if (connectionId('Beta')) chosen.set('betaId', connectionId('Beta'));
        return start(`/Comparisons/RunAgain?${chosen}`);
    },
    deleted: async id => {
        if (id !== shownId) return;
        shownId = null;
        results.clear();
        show('');
        await showLast();
    }
});

cancel.addEventListener('click', async () => {
    cancel.disabled = true;
    try { await post('/Comparisons/Cancel'); }
    catch (error) { show(error.message, 'error'); }
});

procedures.addEventListener('change', update);
structure.addEventListener('change', update);
data.addEventListener('change', update);
chooseTables.addEventListener('click', () => choose(connectionId('Alpha'), connectionId('Beta')));
document.addEventListener('connections-changed', update);

// A comparison still running is followed; otherwise the last one is shown.
get('/Comparisons/Status')
    .then(status => status.running ? watch() : showLast(status))
    .catch(error => show(error.message, 'error'));
