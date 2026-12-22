// The export dialog: preview, copy and download of one generated script.
import { post } from './api.js';

const dialog = document.querySelector('#export-dialog');
const source = dialog.querySelector('#export-source');
const mode = dialog.querySelector('#export-mode');
const modeField = dialog.querySelector('[data-role="mode-field"]');
const summary = dialog.querySelector('[data-role="summary"]');
const message = dialog.querySelector('[data-role="message"]');
const preview = dialog.querySelector('.script');
const copy = dialog.querySelector('[data-action="copy"]');
const download = dialog.querySelector('[data-action="download"]');

const previewLines = 500;

let target = null;
let script = '';
let request = 0;

function show(text, kind = '') {
    message.textContent = text;
    message.className = `message ${kind}`;
    message.hidden = !text;
}

async function generate() {
    const current = ++request;
    script = '';
    preview.textContent = '';
    summary.textContent = '';
    copy.disabled = download.disabled = true;
    show('Generating…');

    try {
        const result = await post('/Export/Script', { ...target, source: source.value, mode: mode.value });
        if (current !== request) return; // the source changed or the dialog closed

        script = result.script;
        const lines = script.split('\n');
        preview.textContent = lines.slice(0, previewLines).join('\n');
        preview.scrollTop = 0;
        summary.textContent = lines.length > previewLines
            ? `First ${previewLines} of ${lines.length.toLocaleString()} lines. Copy and download take all of it.`
            : '';
        show(result.warnings.join('\n'), 'warning');
        copy.disabled = download.disabled = false;
    } catch (error) {
        if (current === request) show(error.message, 'error');
    }
}

export function openExport(comparisonId, itemIds, side, hasData) {
    target = { comparisonId, itemIds };
    source.value = side;
    mode.value = 'insert'; // the safest choice each time
    modeField.hidden = !hasData;
    dialog.showModal();
    generate();
}

source.addEventListener('change', generate);
mode.addEventListener('change', generate);
dialog.querySelector('[data-action="close"]').addEventListener('click', () => dialog.close());
dialog.addEventListener('close', () => request++);

copy.addEventListener('click', async () => {
    try {
        await navigator.clipboard.writeText(script);
        show('Copied.', 'ok');
    } catch {
        show('The browser did not allow copying. Use download instead.', 'error');
    }
});

download.addEventListener('click', () => {
    const stamp = new Date().toISOString().slice(0, 16).replace(/[-:]/g, '').replace('T', '-');
    const link = document.createElement('a');
    // The mark at the start makes SSMS and sqlcmd read non-Latin text correctly.
    link.href = URL.createObjectURL(new Blob(['\uFEFF', script], { type: 'application/sql' }));
    link.download = `panda-${source.value}-${stamp}.sql`;
    link.click();
    setTimeout(() => URL.revokeObjectURL(link.href), 1000);
});
