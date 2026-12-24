// The concierge's conversation (ConciergePanel.razor): keeps its newest line in view.
window.taConcierge = {
    showLast: log => { if (log) { log.scrollTop = log.scrollHeight; } }
};
