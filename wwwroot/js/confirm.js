const dialog = document.querySelector('#remove-dialog');

/** Resolves to true only when the remove button is pressed. */
export function confirmRemove(question) {
    dialog.querySelector('#remove-question').textContent = question;
    dialog.returnValue = '';
    dialog.showModal();
    return new Promise(resolve =>
        dialog.addEventListener('close', () => resolve(dialog.returnValue === 'remove'), { once: true }));
}
