<?php
final class WGPlayer
{
    const NOME_CARTELLA_DATI = 'app_data';

    private $cartellaDati = '';
    private $cartellaLog = '';

    public function __construct()
    {
        try {
            $radice = realpath(__DIR__);

            if (is_string($radice) && $radice !== '') {
                $this->cartellaDati = $radice . DIRECTORY_SEPARATOR . self::NOME_CARTELLA_DATI;
                $this->cartellaLog = $this->cartellaDati . DIRECTORY_SEPARATOR . 'log';
            }
        } catch (Throwable $ex) {
            $this->ScriviLogDiEmergenza('Errore nella preparazione dei percorsi: ' . $ex->getMessage());
        }
    }

    public function GestisciErrorePhp($numero, $messaggio, $file = '', $riga = 0)
    {
        if (!(error_reporting() & $numero)) {
            return false;
        }

        if ($numero === E_DEPRECATED || $numero === E_USER_DEPRECATED) {
            $this->ScriviLog('Avviso di deprecazione PHP: ' . $messaggio . ' in ' . $file . ':' . $riga);
            return true;
        }

        throw new ErrorException($messaggio, 0, $numero, $file, $riga);
    }

    public function GestisciChiusura()
    {
        try {
            $ultimoErrore = error_get_last();

            if (!is_array($ultimoErrore)) {
                return;
            }

            $tipiFatali = array(E_ERROR, E_PARSE, E_CORE_ERROR, E_COMPILE_ERROR, E_USER_ERROR);

            if (in_array($ultimoErrore['type'], $tipiFatali, true)) {
                $this->ScriviLog('Errore fatale PHP: ' . $ultimoErrore['message'] . ' in ' . $ultimoErrore['file'] . ':' . $ultimoErrore['line']);
            }
        } catch (Throwable $ex) {
            $this->ScriviLogDiEmergenza('Errore nella gestione della chiusura: ' . $ex->getMessage());
        }
    }

    public function ImpostaIntestazioni()
    {
        try {
            if (headers_sent()) {
                $this->ScriviLog('Intestazioni HTTP gia\' inviate.');
                return;
            }

            header('Content-Type: text/html; charset=utf-8');
        } catch (Throwable $ex) {
            $this->ScriviLog('Errore nell\'impostazione delle intestazioni HTTP.', $ex);
        }
    }

    public function IdVideoSicuro()
    {
        try {
            if (!isset($_GET['v'])) {
                return '';
            }

            $v = $_GET['v'];

            if (!is_string($v) || $v === '') {
                return '';
            }

            $v = trim($v);

            if (preg_match('/^[A-Za-z0-9_\-]{11}$/', $v) !== 1) {
                return '';
            }

            return $v;
        } catch (Throwable $ex) {
            $this->ScriviLog('Errore nella lettura dell\'identificativo del video.', $ex);
            return '';
        }
    }

    public function ScriviLog($messaggio, $eccezione = null)
    {
        try {
            $indirizzo = isset($_SERVER['REMOTE_ADDR']) ? (string)$_SERVER['REMOTE_ADDR'] : '-';
            $riga = gmdate('Y-m-d H:i:s') . ' UTC | ' . $indirizzo . ' | ' . $messaggio;

            $corrente = $eccezione;

            while ($corrente instanceof Throwable) {
                $riga .= PHP_EOL . '    ' . get_class($corrente) . ': ' . $corrente->getMessage() . ' in ' . $corrente->getFile() . ':' . $corrente->getLine();
                $riga .= PHP_EOL . '    ' . str_replace("\n", PHP_EOL . '    ', $corrente->getTraceAsString());
                $corrente = $corrente->getPrevious();
            }

            $riga .= PHP_EOL;
            $scritto = false;

            if ($this->PreparaCartellaLog()) {
                $fileLog = $this->cartellaLog . DIRECTORY_SEPARATOR . 'player_' . gmdate('Y-m-d') . '.log';

                try {
                    $scritto = file_put_contents($fileLog, $riga, FILE_APPEND | LOCK_EX) !== false;
                } catch (Throwable $ex) {
                    $scritto = false;
                    $this->ScriviLogDiEmergenza('Scrittura del log non riuscita: ' . $ex->getMessage());
                }
            }

            if (!$scritto) {
                $this->ScriviLogDiEmergenza($riga);
            }
        } catch (Throwable $ex) {
            $this->ScriviLogDiEmergenza('Errore nella scrittura del log: ' . $ex->getMessage() . ' | Messaggio originale: ' . $messaggio);
        }
    }

    private function PreparaCartellaLog()
    {
        try {
            if ($this->cartellaDati === '' || $this->cartellaLog === '') {
                return false;
            }

            $this->CreaCartella($this->cartellaDati);
            $this->ProteggiCartellaDati();
            $this->CreaCartella($this->cartellaLog);

            return is_dir($this->cartellaLog) && is_writable($this->cartellaLog);
        } catch (Throwable $ex) {
            $this->ScriviLogDiEmergenza('Preparazione della cartella dei log non riuscita: ' . $ex->getMessage());
            return false;
        }
    }

    private function CreaCartella($cartella)
    {
        if (is_dir($cartella)) {
            return;
        }

        try {
            mkdir($cartella, 0755, true);
        } catch (Throwable $ex) {
            if (!is_dir($cartella)) {
                throw $ex;
            }
        }
    }

    private function ProteggiCartellaDati()
    {
        $fileProtezione = $this->cartellaDati . DIRECTORY_SEPARATOR . '.htaccess';

        if (is_file($fileProtezione)) {
            return;
        }

        $contenuto = "<IfModule mod_authz_core.c>\nRequire all denied\n</IfModule>\n<IfModule !mod_authz_core.c>\nOrder allow,deny\nDeny from all\n</IfModule>\n";

        file_put_contents($fileProtezione, $contenuto, LOCK_EX);
    }

    private function ScriviLogDiEmergenza($messaggio)
    {
        try {
            error_log('WGPlayer: ' . $messaggio);
        } catch (Throwable $ex) {
        }
    }
}

$wgIdVideo = '';

try {
    $wgPlayer = new WGPlayer();
    set_error_handler(array($wgPlayer, 'GestisciErrorePhp'));
    register_shutdown_function(array($wgPlayer, 'GestisciChiusura'));
    $wgPlayer->ImpostaIntestazioni();
    $wgIdVideo = $wgPlayer->IdVideoSicuro();
} catch (Throwable $ex) {
    $wgIdVideo = '';

    try {
        error_log('WGPlayer: errore non gestito: ' . $ex->getMessage() . ' in ' . $ex->getFile() . ':' . $ex->getLine());
    } catch (Throwable $ex2) {
    }
}
?>
<!DOCTYPE html>
<html>
<head>
    <title>Player</title>
    <style>
        body, html { margin: 0; padding: 0; height: 100%; width: 100%; overflow: hidden; background-color: #000; }
        #player { width: 100%; height: 100%; border: none; display: block; }
    </style>
</head>
<body>
    <div id="player"></div>
    <script>
        var tag = document.createElement('script');
        tag.src = "https://www.youtube.com/iframe_api";
        var firstScriptTag = document.getElementsByTagName('script')[0];
        firstScriptTag.parentNode.insertBefore(tag, firstScriptTag);

        var player;
        var wgIdVideo = '<?php echo htmlspecialchars($wgIdVideo, ENT_QUOTES, 'UTF-8'); ?>';

        function wgInvia(messaggio) {
            try {
                if (window.chrome && window.chrome.webview) {
                    window.chrome.webview.postMessage(messaggio);
                }
            } catch (e) { }
        }

        function onYouTubeIframeAPIReady() {
            try {
                if (!wgIdVideo) {
                    wgInvia('video_unavailable');
                    return;
                }
                player = new YT.Player('player', {
                    height: '100%',
                    width: '100%',
                    videoId: wgIdVideo,
                    playerVars: {
                        'autoplay': 1,
                        'rel': 0,
                        'enablejsapi': 1,
                        'modestbranding': 1,
                        'playsinline': 1,
                        'disablekb': 1,
                        'iv_load_policy': 3
                    },
                    events: {
                        'onReady': onPlayerReady,
                        'onStateChange': onPlayerStateChange,
                        'onError': onPlayerError
                    }
                });
            } catch (e) {
                wgInvia('JS_ERR_INIT_PLAYER: ' + e.message);
            }
        }

        function onPlayerReady(event) {
            try {
                event.target.playVideo();
                wgInvia('ready');
            } catch (e) {
                wgInvia('JS_ERR_READY: ' + e.message);
            }
        }

        function onPlayerStateChange(event) {
            try {
                if (event.data == YT.PlayerState.PLAYING) {
                    wgInvia('playing');
                } else if (event.data == YT.PlayerState.PAUSED) {
                    wgInvia('paused');
                } else if (event.data == YT.PlayerState.ENDED) {
                    wgInvia('ended');
                } else if (event.data == YT.PlayerState.BUFFERING) {
                    wgInvia('playing');
                }
            } catch (e) {
                wgInvia('JS_ERR_STATO: ' + e.message);
            }
        }

        function onPlayerError(event) {
            try {
                var codice = event.data;
                if (codice == 100 || codice == 101 || codice == 150) {
                    wgInvia('video_unavailable');
                } else {
                    wgInvia('ERR_VIDEO: ' + codice);
                }
            } catch (e) {
                wgInvia('ERR_VIDEO: sconosciuto');
            }
        }

        function wgNumeroValido(n) {
            return (typeof n === 'number') && isFinite(n);
        }

        function wgPlay() {
            try {
                if (player && player.playVideo) player.playVideo();
            } catch (e) { }
        }

        function wgPause() {
            try {
                if (player && player.pauseVideo) player.pauseVideo();
            } catch (e) { }
        }

        function wgScorri(sec) {
            try {
                if (!player || !player.seekTo || !player.getCurrentTime) return;
                if (!wgNumeroValido(sec)) return;
                var pos = player.getCurrentTime();
                if (!wgNumeroValido(pos)) pos = 0;
                wgVaiA(pos + sec);
            } catch (e) { }
        }

        function wgVaiA(sec) {
            try {
                if (!player || !player.seekTo) return;
                if (!wgNumeroValido(sec)) return;
                if (sec < 0) sec = 0;
                var durata = wgDurata();
                if (durata > 0 && sec > durata) sec = durata;
                player.seekTo(sec, true);
            } catch (e) { }
        }

        function wgDurata() {
            try {
                if (player && player.getDuration) {
                    var d = player.getDuration();
                    if (wgNumeroValido(d) && d > 0) return d;
                }
                return -1;
            } catch (e) {
                return -1;
            }
        }

        function wgTempo() {
            try {
                var t = -1;
                var d = -1;
                var s = -1;

                if (player) {
                    if (player.getCurrentTime) {
                        t = player.getCurrentTime();
                    }
                    if (player.getDuration) {
                        d = player.getDuration();
                    }
                    if (player.getPlayerState) {
                        s = player.getPlayerState();
                    }
                }

                if (!wgNumeroValido(t)) t = -1;
                if (!wgNumeroValido(d)) d = -1;
                if (!wgNumeroValido(s)) s = -1;

                return { t: t, d: d, s: s };
            } catch (e) {
                return { t: -1, d: -1, s: -1 };
            }
        }

        function wgTitolo() {
            try {
                if (player && player.getVideoData) {
                    var dati = player.getVideoData();
                    if (dati && dati.title) return dati.title;
                }
                return '';
            } catch (e) {
                return '';
            }
        }

        function wgVolume(delta) {
            try {
                if (player && player.getVolume && player.setVolume) {
                    if (!wgNumeroValido(delta)) return;
                    var v = player.getVolume() + (delta * 100);
                    if (!wgNumeroValido(v)) return;
                    player.setVolume(Math.max(0, Math.min(100, v)));
                }
            } catch (e) { }
        }

        function wgVelocita(vel) {
            try {
                if (player && player.setPlaybackRate) {
                    if (!wgNumeroValido(vel)) return;
                    player.setPlaybackRate(vel);
                }
            } catch (e) { }
        }

        function wgToggle() {
            try {
                if (player && player.getPlayerState) {
                    if (player.getPlayerState() == YT.PlayerState.PLAYING) {
                        player.pauseVideo();
                    } else {
                        player.playVideo();
                    }
                }
            } catch (e) { }
        }
    </script>
</body>
</html>
