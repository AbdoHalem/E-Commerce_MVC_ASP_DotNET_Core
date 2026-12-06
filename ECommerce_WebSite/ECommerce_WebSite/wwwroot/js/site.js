// Please see documentation at https://learn.microsoft.com/aspnet/core/client-side/bundling-and-minification
// for details on configuring this project to bundle and minify static web assets.

// Write your JavaScript code.
document.addEventListener("DOMContentLoaded", function () {
    const sortSelect = document.getElementById("sortSelect");
    if (sortSelect) {
        sortSelect.addEventListener("change", function () {
            this.form.submit();
        });
    }
});

// Handle CSP-compliant confirmation dialogs on buttons and forms
document.addEventListener("click", function (e) {
    const btn = e.target.closest("button[data-confirm]");
    if (btn && !confirm(btn.dataset.confirm)) {
        e.preventDefault();
    }
});

document.addEventListener("submit", function (e) {
    const msg = e.target.dataset && e.target.dataset.confirm;
    if (msg && !confirm(msg)) {
        e.preventDefault();
    }
});