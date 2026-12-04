// Motore di WinGabriel nella pagina che ospita l'editor online (Euro-Office / ONLYOFFICE) aperto nella scheda nascosta del browser.
// L'editor si manovra con il modo documentato: un plugin di sistema (WGEditorPlugin.html) che esegue i comandi con l'Office JS API
// (Asc.plugin.callCommand, ToJSON, FromJSON, ApiParagraph, ApiRange...). Niente funzioni interne e niente controllo della versione:
// se il plugin non parte o non risponde alla prova di funzionamento (wg.prova) si ripiega sul vecchio sistema.
(function () {
    'use strict';
    var S = { pronto: false, errore: '', ultima: '', letta: '' };
    var GUID = 'asc.{4F2E6B1C-7A3D-4E58-9C21-0D8B5A6E3F47}';

    function impronta(s) {
        var x = 5381;
        for (var i = 0; i < s.length; i++) x = ((x << 5) + x + s.charCodeAt(i)) | 0;
        return x + ':' + s.length;
    }

    function plugin() { return window.__wgPlugin || null; }

    window.wg = {
        // Crea l'editor con la configurazione data (quella di Nextcloud) più il plugin di sistema; "radice" è l'indirizzo dove la pagina
        // serve i file del plugin (wg-plugin/config.json e wg-plugin/index.html).
        avvia: function (cfg, radice) {
            cfg.width = '100%'; cfg.height = '100%';
            cfg.editorConfig = cfg.editorConfig || {};
            cfg.editorConfig.plugins = { autostart: [GUID], pluginsData: [radice + 'wg-plugin/config.json'] };
            cfg.events = cfg.events || {};
            cfg.events.onDocumentReady = function () { S.pronto = true; };
            cfg.events.onError = function (e) { S.errore = JSON.stringify((e && e.data) || e || ''); };
            new window.DocsAPI.DocEditor('wged', cfg);
        },
        // {"pronto":bool,"plugin":bool,"errore":""}
        stato: function () { return JSON.stringify({ pronto: S.pronto, plugin: !!plugin(), errore: S.errore }); },
        // Prova di funzionamento: "ok" se il plugin raggiunge l'API del documento.
        prova: function () { var p = plugin(); return p ? p.prova() : Promise.resolve('!plugin non attivo'); },
        // Il documento come JSON dell'API. Si ricorda com'era al momento della lettura: applica() può rifiutare se nel frattempo è cambiato.
        leggi: function () {
            var p = plugin(); if (!p) return Promise.resolve('!plugin non attivo');
            return p.leggi().then(function (s) {
                if (typeof s === 'string' && s.charAt(0) !== '!') S.letta = impronta(s);
                return s;
            });
        },
        // Controllo leggero: "=" se il documento è uguale all'ultimo controllo, "c" se è cambiato (non tocca la lettura ricordata da leggi).
        cambiato: function () {
            var p = plugin(); if (!p) return Promise.resolve('!plugin non attivo');
            return p.leggi().then(function (s) {
                if (typeof s !== 'string' || s.charAt(0) === '!') return s;
                var h = impronta(s);
                if (h === S.ultima) return '=';
                S.ultima = h;
                return 'c';
            });
        },
        // I nomi degli stili di paragrafo: {"139":"Heading 1",...}
        stili: function () { var p = plugin(); return p ? p.stili() : Promise.resolve('!plugin non attivo'); },
        // Applica le operazioni (JSON) nell'ordine; "ok", "!cambiato" (il documento non è più quello letto per ultimo: non si applica niente)
        // o "!" e il motivo. Dopo, la prossima lettura riporta sempre il documento.
        applica: function (ops, controllaLettura) {
            var p = plugin(); if (!p) return Promise.resolve('!plugin non attivo');
            var atteso = controllaLettura ? S.letta : '';
            return p.applica(ops, atteso);
        }
    };
})();
