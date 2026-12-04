#!/bin/bash
# rinforza-server.sh - rinforza il server di WinGabriel (Aruba, "wingabriel"). Si lancia come root, una volta; rilanciarlo non fa danni.
#
# 1. l'estrazione degli articoli non parte da PHP: chi mette articoli in coda (ora nuovi-articoli.py; la vecchia pagina quotidiano.php è stata tolta) scrive un file di richiesta, e un'unità di systemd
#    (wingabriel-estrai.path) lo vede e avvia l'estrazione. Così PHP può fare a meno di exec.
# 2. PHP del sito wingabriel.net: vietate le funzioni che eseguono comandi (exec, system, shell_exec, passthru, proc_open, popen,
#    pcntl_exec, pcntl_fork, dl) e file aperti solo nelle cartelle del sito e dei suoi dati (open_basedir). Se dopo il cambio il sito
#    non risponde, si rimette la configurazione di prima (tenuta in memoria, nessuna copia su disco).
#    Il sito personale (gabrielpappalardo.name) non si tocca.
# 3. Il codice del sito diventa di root, in sola lettura per PHP (che gira come wingabriel): un buco in PHP non può riscrivere i .php.
# 4. Controllo d'integrità: wingabriel-impronte ogni 10 minuti, con mail se cambiano file importanti.
# 5. Aggiornamenti di sicurezza automatici del sistema (unattended-upgrades).
set -euo pipefail
ORIGINE="$(cd "$(dirname "$0")" && pwd)"
SITO=/var/www/html/wingabriel.net
POOL=/etc/php/8.3/fpm/pool.d/wingabriel.net.conf
CARTELLA_SITO_PRIVATA=/var/lib/wingabriel-sito

[ "$(id -u)" = 0 ] || { echo "Serve root"; exit 1; }
[ "$(hostname)" = wingabriel ] || { echo "Questo script va lanciato su Aruba (wingabriel), non su $(hostname)"; exit 1; }

prova_sito() {
  # il sito risponde come deve? (passando da nginx, come gli utenti)
  local esito=0
  curl -sf -m 20 -o /dev/null "https://wingabriel.net/giochi/giochi.php?a=giochi" || esito=1
  [ "$(curl -s -m 20 -o /dev/null -w '%{http_code}' 'https://wingabriel.net/segnalazioni/segnalazioni.php?a=segnalazione')" = 404 ] || esito=1
  [ "$(curl -s -m 20 -o /dev/null -w '%{http_code}' -X POST -H 'Content-Type: application/json' -d '{"mb":"0","tk":"0","b":"0"}' 'https://wingabriel.net/chat/chat.php?a=invia')" = 404 ] || esito=1
  curl -sf -m 20 -o /dev/null "https://wingabriel.net/download/scarica.php?file=x64" || esito=1
  curl -sf -m 20 -o /dev/null "https://wingabriel.net/quotidianoapi.php" || esito=1
  return $esito
}

echo "== 1. estrazione del quotidiano senza exec"
cat > /etc/systemd/system/wingabriel-estrai.service <<'EOF'
[Unit]
Description=WinGabriel: estrazione degli articoli del quotidiano in coda

[Service]
Type=oneshot
User=wingabriel
Group=www-data
Environment=PLAYWRIGHT_BROWSERS_PATH=/opt/wingabriel-sito/browsers
ExecStart=/opt/wingabriel-sito/venv/bin/python /var/lib/wingabriel-sito/estrai.py
TimeoutStartSec=1h
EOF
cat > /etc/systemd/system/wingabriel-estrai.path <<'EOF'
[Unit]
Description=WinGabriel: avvia l'estrazione quando un articolo viene messo in coda

[Path]
PathModified=/var/lib/wingabriel-sito/estrai.richiesta
Unit=wingabriel-estrai.service

[Install]
WantedBy=multi-user.target
EOF
install -m 660 -o wingabriel -g www-data /dev/null "$CARTELLA_SITO_PRIVATA/estrai.richiesta" 2>/dev/null || true
systemctl daemon-reload
systemctl enable --now wingabriel-estrai.path >/dev/null
python3 - "$SITO/quotidiano.php" <<'PY'
import os, sys
p = sys.argv[1]
if not os.path.exists(p):
    print("quotidiano.php: non c'è più, niente da fare")
    sys.exit(0)
s = open(p, encoding='utf-8').read()
vecchio = "    @exec('nohup ' . COMANDO_ESTRAZIONE . ' > /dev/null 2>&1 &');"
nuovo = ("    // PHP non esegue comandi: scrive il file di richiesta e systemd (wingabriel-estrai.path) avvia estrai.py\n"
         "    @file_put_contents('/var/lib/wingabriel-sito/estrai.richiesta', (string) microtime(true), LOCK_EX);")
if vecchio in s:
    s = s.replace(vecchio, nuovo)
    open(p, 'w', encoding='utf-8').write(s)
    print('quotidiano.php: exec tolto')
elif 'estrai.richiesta' in s:
    print('quotidiano.php: già fatto')
else:
    sys.exit('quotidiano.php: riga di exec non trovata, non tocco niente')
PY

echo "== 2. PHP del sito wingabriel.net più chiuso"
ORIGINALE="$(cat "$POOL")"
if ! grep -q '^php_admin_value\[disable_functions\]' "$POOL"; then
  cat >> "$POOL" <<'EOF'
; rinforza-server.sh: niente funzioni che eseguono comandi, file solo nelle cartelle del sito e dei suoi dati
php_admin_value[disable_functions] = exec,passthru,shell_exec,system,proc_open,popen,pcntl_exec,pcntl_fork,dl
php_admin_value[open_basedir] = /var/www/html/wingabriel.net/:/var/lib/wingabriel-giochi/:/var/lib/wingabriel-giochi-beta/:/var/lib/wingabriel-segnalazioni/:/var/lib/wingabriel-sito/:/dev/shm/wingabriel-chat/:/dev/shm/wingabriel-chat-beta/:/tmp/:/dev/urandom
EOF
fi
if php-fpm8.3 -t >/dev/null 2>&1; then
  systemctl reload php8.3-fpm
  sleep 2
  if prova_sito; then
    echo "PHP chiuso: il sito risponde"
  else
    echo "ATTENZIONE: con le restrizioni il sito non risponde: rimetto la configurazione di prima"
    printf '%s\n' "$ORIGINALE" > "$POOL"
    systemctl reload php8.3-fpm
    exit 1
  fi
else
  echo "ATTENZIONE: configurazione di PHP-FPM non valida: rimetto quella di prima"
  printf '%s\n' "$ORIGINALE" > "$POOL"
  exit 1
fi

echo "== 3. codice del sito di root, in sola lettura per PHP"
find "$SITO" \( -path "$SITO/rilasci" -o -path "$SITO/download" \) -prune -o -user wingabriel -print0 | xargs -0 -r chown root:www-data
find "$SITO" \( -path "$SITO/rilasci" -o -path "$SITO/download" \) -prune -o -type f -perm /022 -print0 | xargs -0 -r chmod go-w
chown root:www-data "$SITO"
prova_sito || { echo "ATTENZIONE: dopo il cambio di proprietario il sito non risponde"; exit 1; }

echo "== 4. controllo d'integrità"
install -m 755 -o root -g root "$ORIGINE/wingabriel-impronte" /usr/local/bin/wingabriel-impronte
sed -i 's/\r$//' /usr/local/bin/wingabriel-impronte
cat > /etc/systemd/system/wingabriel-impronte.service <<'EOF'
[Unit]
Description=WinGabriel: controllo d'integrità dei file del server

[Service]
Type=oneshot
ExecStart=/usr/local/bin/wingabriel-impronte controlla
Nice=10
IOSchedulingClass=idle
EOF
cat > /etc/systemd/system/wingabriel-impronte.timer <<'EOF'
[Unit]
Description=WinGabriel: controllo d'integrità ogni 10 minuti

[Timer]
OnBootSec=5min
OnUnitActiveSec=10min

[Install]
WantedBy=timers.target
EOF
systemctl daemon-reload
/usr/local/bin/wingabriel-impronte aggiorna
systemctl enable --now wingabriel-impronte.timer >/dev/null

echo "== 5. aggiornamenti di sicurezza automatici"
if ! dpkg -s unattended-upgrades >/dev/null 2>&1; then
  DEBIAN_FRONTEND=noninteractive apt-get install -y -q unattended-upgrades >/dev/null
fi
cat > /etc/apt/apt.conf.d/20auto-upgrades <<'EOF'
APT::Periodic::Update-Package-Lists "1";
APT::Periodic::Unattended-Upgrade "1";
EOF
systemctl enable --now unattended-upgrades >/dev/null 2>&1 || true

# le modifiche di questo script sono quelle giuste: la fotografia del controllo d'integrità parte da qui
/usr/local/bin/wingabriel-impronte aggiorna
echo "Fatto."
