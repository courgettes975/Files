// Copyright (c) NEXUS
// Licensed under the MIT License.

// Bridge between xterm.js and the pseudo console of the app.
// Messages to the app: "i:" + typed text, "r:" + columns + "," + rows.
// Messages from the app: console output, written as is.
(function () {
	const dark = new URLSearchParams(location.search).get('theme') !== 'light';
	const theme = dark
		? { background: '#1e1e1e', foreground: '#d4d4d4', cursor: '#d4d4d4', selectionBackground: '#264f78' }
		: { background: '#ffffff', foreground: '#1e1e1e', cursor: '#1e1e1e', selectionBackground: '#add6ff' };
	document.body.style.background = theme.background;

	const host = document.getElementById('terminal');
	const term = new Terminal({
		fontFamily: '"Cascadia Mono", Consolas, "Courier New", monospace',
		fontSize: 14,
		cursorBlink: true,
		scrollback: 5000,
		theme: theme
	});
	const fit = new FitAddon.FitAddon();
	term.loadAddon(fit);
	term.open(host);

	const send = function (message) { window.chrome.webview.postMessage(message); };

	let lastSize = '';
	const reportSize = function () {
		try { fit.fit(); } catch (e) { }
		const size = term.cols + ',' + term.rows;
		if (size !== lastSize) {
			lastSize = size;
			send('r:' + size);
		}
	};

	term.onData(function (data) { send('i:' + data); });

	// Ctrl+C copies when text is selected, Ctrl+V pastes through the browser
	term.attachCustomKeyEventHandler(function (e) {
		if (e.type !== 'keydown' || !e.ctrlKey || e.altKey)
			return true;
		const key = e.key.toLowerCase();
		if (key === 'c' && term.hasSelection()) {
			navigator.clipboard.writeText(term.getSelection());
			term.clearSelection();
			return false;
		}
		return key !== 'v';
	});

	window.chrome.webview.addEventListener('message', function (e) { term.write(e.data); });
	new ResizeObserver(reportSize).observe(host);
	window.addEventListener('focus', function () { term.focus(); });

	reportSize();
	term.focus();
})();
