(function () {
    'use strict';

    var editor = null;
    var pending = null;
    var changeTimer = null;
    var currentTheme = 'dark';
    var themesDefined = false;

    function post(message) {
        if (window.chrome && window.chrome.webview) {
            window.chrome.webview.postMessage(JSON.stringify(message));
        }
    }

    function defineThemes() {
        if (themesDefined) {
            return;
        }
        themesDefined = true;

        monaco.editor.defineTheme('krypt-light', {
            base: 'vs',
            inherit: true,
            rules: [],
            colors: {
                'editor.background': '#FFFFFF',
                'editorGutter.background': '#FFFFFF'
            }
        });

        monaco.editor.defineTheme('krypt-dark', {
            base: 'vs-dark',
            inherit: true,
            rules: [],
            colors: {
                'editor.background': '#202020',
                'editorGutter.background': '#202020'
            }
        });
    }

    function applyTheme(theme) {
        currentTheme = theme === 'light' ? 'light' : 'dark';
        document.body.classList.toggle('light', currentTheme === 'light');
        if (editor) {
            monaco.editor.setTheme(currentTheme === 'light' ? 'krypt-light' : 'krypt-dark');
        }
    }

    function scheduleChange() {
        if (changeTimer) {
            clearTimeout(changeTimer);
        }
        changeTimer = setTimeout(function () {
            changeTimer = null;
            if (editor) {
                post({ type: 'change', text: editor.getValue() });
            }
        }, 100);
    }

    function createEditor(state) {
        defineThemes();

        monaco.languages.json.jsonDefaults.setDiagnosticsOptions({
            validate: true,
            allowComments: false,
            enableSchemaRequest: false,
            schemaValidation: 'warning',
            comments: 'error',
            trailingCommas: 'error',
            schemas: [
                {
                    uri: 'https://krypt.flags/allowlist.json',
                    fileMatch: ['*'],
                    schema: state.schema
                }
            ]
        });

        var model = monaco.editor.createModel(
            state.value,
            'json',
            monaco.Uri.parse('https://krypt.flags/ClientAppSettings.json')
        );

        editor = monaco.editor.create(document.getElementById('editor'), {
            model: model,
            theme: currentTheme === 'light' ? 'krypt-light' : 'krypt-dark',
            automaticLayout: true,
            minimap: { enabled: false },
            fontSize: 14,
            lineHeight: 21,
            fontFamily: "'Cascadia Mono', 'Cascadia Code', Consolas, 'Courier New', monospace",
            lineNumbersMinChars: 3,
            scrollBeyondLastLine: false,
            tabSize: 2,
            insertSpaces: true,
            wordWrap: 'on',
            wrappingIndent: 'indent',
            folding: true,
            glyphMargin: false,
            renderLineHighlight: 'line',
            scrollbar: {
                verticalScrollbarSize: 10,
                horizontalScrollbarSize: 10,
                alwaysConsumeMouseWheel: false
            },
            padding: { top: 10, bottom: 10 },
            fixedOverflowWidgets: true,
            contextmenu: true,
            quickSuggestions: { other: true, comments: false, strings: true },
            suggestOnTriggerCharacters: true,
            bracketPairColorization: { enabled: true },
            guides: { bracketPairs: false, indentation: true },
            stickyScroll: { enabled: false }
        });

        editor.onDidChangeModelContent(function () {
            scheduleChange();
        });

        editor.addCommand(monaco.KeyMod.CtrlCmd | monaco.KeyCode.KeyS, function () {
            post({ type: 'save' });
        });

        document.body.classList.add('ready');
        post({ type: 'ready' });
        scheduleChange();
    }

    function init(schema, value, theme) {
        var state = {
            schema: schema,
            value: typeof value === 'string' ? value : '{}\n',
            theme: theme
        };

        if (editor) {
            applyTheme(theme);
            setText(state.value);
            return;
        }

        pending = state;
        applyTheme(theme);

        if (window.__monacoLoaded) {
            try {
                createEditor(pending);
                pending = null;
            } catch (err) {
                post({ type: 'error', message: String(err) });
            }
        }
    }

    function getText() {
        if (editor) {
            return editor.getValue();
        }
        return pending ? pending.value : '';
    }

    function setText(text) {
        if (!editor) {
            if (pending) {
                pending.value = text;
            }
            return;
        }

        var model = editor.getModel();
        if (!model || model.getValue() === text) {
            return;
        }

        editor.pushUndoStop();
        editor.executeEdits('krypt', [
            { range: model.getFullModelRange(), text: text }
        ]);
        editor.pushUndoStop();
    }

    function revealKey(key) {
        if (!editor) {
            return;
        }

        var model = editor.getModel();
        if (!model) {
            return;
        }

        var text = model.getValue();
        var index = text.indexOf('"' + key + '"');
        if (index < 0) {
            return;
        }

        var start = model.getPositionAt(index);
        var end = model.getPositionAt(index + key.length + 2);
        editor.setSelection(new monaco.Selection(start.lineNumber, start.column, end.lineNumber, end.column));
        editor.revealLineInCenterIfOutsideViewport(start.lineNumber, monaco.editor.ScrollType.Smooth);
        editor.focus();
    }

    function focus() {
        if (editor) {
            editor.focus();
        }
    }

    window.krypt = {
        init: init,
        getText: getText,
        setText: setText,
        revealKey: revealKey,
        setTheme: applyTheme,
        focus: focus
    };

    window.addEventListener('error', function (event) {
        post({ type: 'error', message: String(event.message || 'Script error') });
    });

    require.config({ baseUrl: location.origin + '/', paths: { vs: 'vs' } });

    require(['vs/editor/editor.main'], function () {
        window.__monacoLoaded = true;
        if (pending) {
            try {
                createEditor(pending);
                pending = null;
            } catch (err) {
                post({ type: 'error', message: String(err) });
            }
        }
    }, function (err) {
        post({ type: 'error', message: 'Monaco failed to load: ' + String(err) });
    });
})();
