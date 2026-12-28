// "Send again" on a code page (ADR 0166): the button rests until another code may go, and the sentence about the wait
// goes away with it. Without this script the button always works and the server says how long to wait.
for (const button of document.querySelectorAll('button[data-ready-in]')) {
    const seconds = Number(button.dataset.readyIn);
    if (seconds > 0) {
        button.disabled = true;
        setTimeout(() => {
            button.disabled = false;
            document.querySelector('[data-again-wait]')?.remove();
        }, seconds * 1000);
    }
}
