const token = () => document.querySelector('input[name="__RequestVerificationToken"]').value;

async function read(response) {
    const text = await response.text();
    let data = null;
    try { data = text ? JSON.parse(text) : null; } catch { /* not JSON: an error page */ }
    if (!response.ok) throw new Error(data?.error ?? `The request failed (${response.status}).`);
    return data;
}

export const get = async url => read(await fetch(url));

export const post = async (url, body) => read(await fetch(url, {
    method: 'POST',
    headers: {
        'RequestVerificationToken': token(),
        ...(body ? { 'Content-Type': 'application/json' } : {})
    },
    body: body ? JSON.stringify(body) : undefined
}));

export async function getHtml(url) {
    const response = await fetch(url);
    if (!response.ok) throw new Error(`The request failed (${response.status}).`);
    return response.text();
}
