#!/usr/bin/env bash
# MedAgent: installazione di prova su Linux, macOS o Windows con WSL2.
#
#   ./pacchetto/installa.sh            il modello veloce, MedGemma 2 E4B (5,1 GB su disco, ~4 GB di RAM)
#   ./pacchetto/installa.sh 26b        anche il modello clinico, MedGemma 2 26B-A4B (17 GB in più su
#                                      disco; in RAM da 4,5 a 17 GB, secondo la RAM del PC)
#
# I due modelli lavorano insieme: il veloce per la chat e le schede, il clinico per i referti (vedi
# strumenti/router.py). Senza il 26B il veloce fa anche il clinico; un 26B già installato resta.
#
# Mette tutto in ~/medagent (o in $MEDAGENT_HOME): il motore Colibri con Gemma 4,
# il modello, goose con un profilo suo (non tocca un goose già installato), le
# ricette e il comando `medagent`. Rilanciarlo aggiorna; i download già fatti e
# verificati non si ripetono. Alla fine guarda com'è fatto il PC: con una scheda
# video adatta scarica anche llama.cpp e misura come far girare i modelli
# (MEDAGENT_SCHEDA=no per non farlo).
set -euo pipefail

QUI="$(cd "$(dirname "$0")" && pwd)"
MEDAGENT_HOME="${MEDAGENT_HOME:-$HOME/medagent}"
SCELTA="${1:-e4b}"

COLIBRI_URL="https://github.com/PaoloPasianot/colibri-gemma"
COLIBRI_RAMO="claude/determined-ride-jnfe39"
GOOSE_VERSIONE="v1.63.0"
PORTA="${MEDAGENT_PORTA:-8000}"
CTX="${MEDAGENT_CTX:-8192}"

# Il modello veloce, sempre; il clinico con l'argomento 26b, o se è già installato.
MODELLO_ID="medgemma-2-e4b"
E4B=(medgemma-2-e4b unsloth/medgemma-2-E4B-it-GGUF medgemma-2-E4B-it-UD-Q4_K_XL.gguf
     a197e29718b3195847f858c85063a519758ecaf4a1e4ecf549843c05c2b4e551 5126245600)
M26B=(medgemma-2-26b unsloth/medgemma-2-26B-A4B-it-GGUF medgemma-2-26B-A4B-it-UD-Q4_K_XL.gguf
      9744ed7f62c5e371355a0ffebb990e23d21c2736faa0ee7a5affa9de50c63956 17010980672)
case "$SCELTA" in
e4b) CON_26B=no; [ -f "$MEDAGENT_HOME/modelli/medgemma-2-26b/config.json" ] && CON_26B=si ;;
26b) CON_26B=si ;;
*) echo "Uso: $0 [e4b|26b]"; exit 2 ;;
esac
# Gli esperti per strato del 26B tenuti in RAM si scelgono sotto, dalla RAM del PC; MEDAGENT_CAP a mano.
CAP="${MEDAGENT_CAP:-}"
RAM_MIN_GB=6; [ "$CON_26B" = si ] && RAM_MIN_GB=8

passo() { printf '\n==> %s\n' "$*"; }
errore() { printf '\nERRORE: %s\n' "$*" >&2; exit 1; }

# ---------------------------------------------------------------- sistema
SISTEMA="$(uname -s)"; ARCH="$(uname -m)"
case "$SISTEMA" in
Linux)
    case "$ARCH" in x86_64|aarch64) ;; *) errore "processore $ARCH non supportato" ;; esac
    GOOSE_PIATTAFORMA="$ARCH-unknown-linux-gnu"
    INSTALLA_PACCHETTI="sudo apt install git make gcc python3 curl bzip2 poppler-utils"
    INSTALLA_PYTHON="sudo apt install python3 (Ubuntu 22.04 o più recente)"
    INSTALLA_OCR="sudo apt install tesseract-ocr tesseract-ocr-ita"
    MEM_GB=$(awk '/MemTotal/ {printf "%d", $2/1048576}' /proc/meminfo) ;;
Darwin)
    case "$ARCH" in arm64) GOOSE_PIATTAFORMA="aarch64-apple-darwin" ;; x86_64) GOOSE_PIATTAFORMA="x86_64-apple-darwin" ;;
        *) errore "processore $ARCH non supportato" ;; esac
    INSTALLA_PACCHETTI="xcode-select --install; brew install libomp git python poppler"
    INSTALLA_PYTHON="brew install python"
    INSTALLA_OCR="brew install tesseract tesseract-lang"
    MEM_GB=$(( $(sysctl -n hw.memsize) / 1073741824 )) ;;
*)
    errore "sistema $SISTEMA non supportato. Su Windows usa WSL2 (vedi docs/installazione.md)." ;;
esac

passo "Controllo i programmi necessari"
manca=""
for p in git make python3 curl tar bzip2; do command -v "$p" >/dev/null || manca="$manca $p"; done
command -v cc >/dev/null || command -v gcc >/dev/null || command -v clang >/dev/null || manca="$manca compilatore-C"
[ -z "$manca" ] || errore "mancano:$manca. Installa con: $INSTALLA_PACCHETTI"
command -v pdftotext >/dev/null || echo "  (consigliato) pdftotext manca: senza, i referti PDF non si leggono. Installa poppler: $INSTALLA_PACCHETTI"
command -v tesseract >/dev/null || echo "  (facoltativo) tesseract manca: senza, scansioni e foto non si leggono. Installa con: $INSTALLA_OCR"
if command -v sha256sum >/dev/null; then SHA="sha256sum"; else SHA="shasum -a 256"; fi

# Colibri vuole Python 3.10 o più recente. Su macOS il primo python3 del PATH è
# spesso il 3.9 di Apple, anche con quello di Homebrew installato: cerca il primo adatto.
trova_python() {
    for p in python3 python3.14 python3.13 python3.12 python3.11 python3.10 \
             /opt/homebrew/bin/python3 /usr/local/bin/python3; do
        if command -v "$p" >/dev/null 2>&1 \
           && "$p" -c 'import sys; sys.exit(0 if sys.version_info >= (3, 10) else 1)' 2>/dev/null; then
            command -v "$p"; return 0
        fi
    done
    return 1
}
PY="$(trova_python)" || errore "serve Python 3.10 o più recente (python3 qui è $(python3 --version 2>&1)). Installa con: $INSTALLA_PYTHON"
echo "  Python: $PY ($("$PY" --version 2>&1))"

if [ "$SISTEMA" = Darwin ] && [ ! -f "$(brew --prefix libomp 2>/dev/null)/include/omp.h" ] \
   && [ ! -f /opt/homebrew/opt/libomp/include/omp.h ] && [ ! -f /usr/local/opt/libomp/include/omp.h ] \
   && [ ! -f /opt/local/include/libomp/omp.h ]; then
    errore "manca libomp: senza, il motore usa un solo core ed è lentissimo. Installa con: brew install libomp"
fi

echo "  RAM: $MEM_GB GB"
[ "$MEM_GB" -ge "$RAM_MIN_GB" ] || echo "  ATTENZIONE: con meno di $RAM_MIN_GB GB di RAM i modelli saranno molto lenti o non partiranno."
if [ "$CON_26B" = si ] && [ -z "$CAP" ]; then
    # Esperti per strato tenuti in RAM (su 128), lasciando spazio agli altri programmi: tutti con
    # 32 GB (il modello ne usa circa 17), 64 con 24 GB (circa 9), 32 con 16 GB (circa 6), 16 sotto
    # (circa 4,5). Gli altri si leggono dal disco quando servono: più ne restano fuori, più è lento.
    if [ "$MEM_GB" -ge 30 ]; then CAP=128; elif [ "$MEM_GB" -ge 22 ]; then CAP=64
    elif [ "$MEM_GB" -ge 14 ]; then CAP=32; else CAP=16; fi
    echo "  esperti del 26B tenuti in RAM: $CAP per strato su 128"
fi

mkdir -p "$MEDAGENT_HOME"/{bin,strumenti,compiti,modelli,log,ricette,goose/config/skills,goose/casa}
LIBERI_GB=$(df -Pk "$MEDAGENT_HOME" | awk 'NR==2 {printf "%d", $4/1048576}')
echo "  disco libero in $MEDAGENT_HOME: $LIBERI_GB GB"
SERVE_GB=0
[ -f "$MEDAGENT_HOME/modelli/${E4B[2]}.ok" ] || SERVE_GB=$((SERVE_GB + 6))
[ "$CON_26B" = si ] && { [ -f "$MEDAGENT_HOME/modelli/${M26B[2]}.ok" ] || SERVE_GB=$((SERVE_GB + 18)); }
[ "$LIBERI_GB" -ge "$SERVE_GB" ] || errore "servono circa $SERVE_GB GB liberi per i modelli"

# ---------------------------------------------------------------- Colibri
passo "Scarico e compilo il motore (Colibri con Gemma 4)"
COLIBRI="$MEDAGENT_HOME/colibri"
# Un modello rimasto acceso continuerebbe a girare con il motore vecchio fino a `medagent ferma`:
# lo spengo prima di aggiornare, così il prossimo comando parte con quello nuovo.
if [ -x "$MEDAGENT_HOME/bin/medagent" ] && [ -f "$MEDAGENT_HOME/medagent.conf" ]; then
    MEDAGENT_HOME="$MEDAGENT_HOME" "$MEDAGENT_HOME/bin/medagent" ferma >/dev/null 2>&1 || true
fi
if [ -d "$COLIBRI/.git" ]; then
    git -C "$COLIBRI" fetch -q --depth 1 origin "$COLIBRI_RAMO"
    git -C "$COLIBRI" checkout -q --detach FETCH_HEAD
else
    git clone -q --depth 1 --branch "$COLIBRI_RAMO" "$COLIBRI_URL" "$COLIBRI"
fi
rm -f "$COLIBRI/c/gemma4"   # sempre ricompilato: così vale l'OpenMP installato adesso
OPZ_MAKE=()
# Sui Mac Apple Silicon i kernel NEON del motore usano il prodotto scalare int8 (sdot): il clang
# di Apple lo abilita già di suo; se questo non lo fa, compila per il processore di questa macchina.
if [ "$(uname -s)" = Darwin ] && [ "$(uname -m)" = arm64 ] \
   && ! echo | clang -dM -E -x c - 2>/dev/null | grep -q __ARM_FEATURE_DOTPROD; then
    OPZ_MAKE=(ARCH=native)
fi
make -C "$COLIBRI/c" -s gemma4 ${OPZ_MAKE[@]+"${OPZ_MAKE[@]}"} >"$MEDAGENT_HOME/log/compilazione.log" 2>&1 \
    || { tail -20 "$MEDAGENT_HOME/log/compilazione.log"; errore "compilazione fallita (log: $MEDAGENT_HOME/log/compilazione.log)"; }
if grep -q 'libomp not found\|single-threaded' "$MEDAGENT_HOME/log/compilazione.log"; then
    echo "  ATTENZIONE: compilato senza OpenMP, cioè su un solo core: sarà molto lento (brew install libomp, poi rilancia)."
fi
echo "  motore pronto: $COLIBRI/c/gemma4"

# ---------------------------------------------------------------- modelli
# Un modello: scaricato (riprendendo un download interrotto), verificato con la sua impronta e
# importato in modelli/ID, dove lo cerca il router. Argomenti: ID REPO GGUF SHA256 BYTE.
installa_modello() {
    local id="$1" repo="$2" gguf="$3" sha="$4" byte="$5"
    passo "Scarico il modello $gguf da Hugging Face"
    local file="$MEDAGENT_HOME/modelli/$gguf"
    if [ -f "$file" ] && [ -f "$file.ok" ]; then
        echo "  già scaricato e verificato"
    else
        # Riprende un download interrotto; se il file è già intero non lo richiede.
        if [ ! -f "$file.part" ] || [ "$(wc -c <"$file.part" | tr -d ' ')" -lt "$byte" ]; then
            curl -L --fail --retry 5 --retry-delay 5 -C - -o "$file.part" \
                "https://huggingface.co/$repo/resolve/main/$gguf"
        fi
        echo "  verifico l'impronta SHA-256..."
        local calcolata
        calcolata=$($SHA "$file.part" | cut -d' ' -f1)
        [ "$calcolata" = "$sha" ] || { rm -f "$file.part"; errore "impronta diversa ($calcolata): file corrotto, rilancia l'installazione"; }
        mv "$file.part" "$file"; touch "$file.ok"
    fi
    "$PY" "$COLIBRI/c/coli" import --out "$MEDAGENT_HOME/modelli/$id" "$file" >"$MEDAGENT_HOME/log/import-$id.log" 2>&1 \
        || { tail -20 "$MEDAGENT_HOME/log/import-$id.log"; errore "import del modello $id fallito"; }
    echo "  modello pronto: $MEDAGENT_HOME/modelli/$id"
}
installa_modello "${E4B[@]}"
[ "$CON_26B" = si ] && installa_modello "${M26B[@]}"
DIR_MODELLO="$MEDAGENT_HOME/modelli/$MODELLO_ID"

# ---------------------------------------------------------------- goose
passo "Scarico goose $GOOSE_VERSIONE"
GOOSE="$MEDAGENT_HOME/bin/goose"
if [ -x "$GOOSE" ] && "$GOOSE" --version 2>/dev/null | grep -q "${GOOSE_VERSIONE#v}"; then
    echo "  già presente"
else
    tmp="$(mktemp -d)"
    curl -L --fail --retry 5 -o "$tmp/goose.tar.bz2" \
        "https://github.com/aaif-goose/goose/releases/download/$GOOSE_VERSIONE/goose-$GOOSE_PIATTAFORMA.tar.bz2"
    tar -xjf "$tmp/goose.tar.bz2" -C "$tmp"
    install -m 755 "$tmp/goose" "$GOOSE"
    rm -rf "$tmp"
fi

passo "Configuro goose (profilo separato in $MEDAGENT_HOME/goose)"
# I percorsi del consulto clinico, tra apici singoli nello YAML (un apice nel percorso si raddoppia)
yaml_apici() { printf '%s' "$1" | sed "s/'/''/g"; }
sed -e "s#@PORTA@#$PORTA#g" -e "s#@MODELLO_ID@#$MODELLO_ID#g" -e "s#@PY@#$(yaml_apici "$PY")#g" \
    -e "s#@CONSULTO@#$(yaml_apici "$MEDAGENT_HOME/strumenti/consulto.py")#g" \
    -e "s#@COMPITO_CONSULTO@#$(yaml_apici "$MEDAGENT_HOME/compiti/consulto.md")#g" \
    "$QUI/goose/config.yaml" >"$MEDAGENT_HOME/goose/config/config.yaml"
cp "$QUI/goose/sistema.md" "$MEDAGENT_HOME/goose/sistema.md"
# Sostituiscono le skill integrate di goose (ricerca web, documentazione di goose).
cp -R "$QUI"/goose/skills/. "$MEDAGENT_HOME/goose/config/skills/"
cp "$QUI"/ricette/*.yaml "$MEDAGENT_HOME/ricette/"
cat >"$MEDAGENT_HOME/medagent.conf" <<EOF
MODELLO_ID="$MODELLO_ID"
DIR_MODELLO="$DIR_MODELLO"
PORTA="$PORTA"
CTX="$CTX"
CAP="$CAP"
PY="$PY"
EOF
install -m 755 "$QUI/medagent" "$MEDAGENT_HOME/bin/medagent"
install -m 755 "$QUI/medagent-shell" "$MEDAGENT_HOME/bin/medagent-shell"
install -m 755 "$QUI/leggi" "$MEDAGENT_HOME/strumenti/leggi"
install -m 755 "$QUI/chiedi" "$MEDAGENT_HOME/strumenti/chiedi"
install -m 755 "$QUI/estrai" "$MEDAGENT_HOME/strumenti/estrai"
for modulo in leggi.py scheda.py modello.py finestra.py coda.py tastiera.py router.py consulto.py \
              hardware.py piano.py motori.py misura.py; do
    install -m 644 "$QUI/$modulo" "$MEDAGENT_HOME/strumenti/$modulo"
done
mkdir -p "$MEDAGENT_HOME/strumenti/pagina" "$MEDAGENT_HOME/arrivo"
for f in index.html pagina.css pagina.js; do install -m 644 "$QUI/pagina/$f" "$MEDAGENT_HOME/strumenti/pagina/$f"; done
cp "$QUI"/compiti/*.md "$MEDAGENT_HOME/compiti/"

passo "Fatto"
cat <<EOF

MedAgent è installato in $MEDAGENT_HOME.
Modello veloce (chat, schede): MedGemma 2 E4B. Modello clinico (referti): $([ "$CON_26B" = si ] && echo "MedGemma 2 26B-A4B, $CAP esperti per strato in RAM" || echo "lo stesso E4B; con 26b si aggiunge il 26B").

Per usarlo:
  $MEDAGENT_HOME/bin/medagent finestra         la finestra: i documenti salvati in $MEDAGENT_HOME/arrivo e le loro schede
  $MEDAGENT_HOME/bin/medagent                  chat con l'agente
  $MEDAGENT_HOME/bin/medagent referto FILE     analisi di un referto con il modello clinico (PDF, Word, scansioni...)
  $MEDAGENT_HOME/bin/medagent estrai FILE      la scheda del documento, ricontrollata sul testo
  $MEDAGENT_HOME/bin/medagent clinico         la chat con il modello clinico
  $MEDAGENT_HOME/bin/medagent ferma            spegne i modelli e libera la RAM

Per scrivere solo "medagent", aggiungi questa riga a ~/.bashrc (o ~/.zshrc):
  export PATH="$MEDAGENT_HOME/bin:\$PATH"
EOF

# Com'è fatto questo PC e come ci possono girare i modelli. Se c'è una scheda video che vale la
# prova (o è un Mac con Apple Silicon), scarica llama.cpp, il motore che la sa usare, nei soli
# pacchetti che servono, poi prova i modelli sul processore e sulla scheda e tiene per ognuno il modo
# più veloce che risponde giusto (piano.json): qualche minuto, una volta sola finché il PC resta
# com'è. Senza una scheda adatta non scarica e non misura niente. MEDAGENT_SCHEDA=no lo salta.
# Un errore qui non conta: l'installazione è già riuscita, e i modelli girano sul processore.
passo "Questo PC"
"$PY" -I "$MEDAGENT_HOME/strumenti/misura.py" --casa "$MEDAGENT_HOME" --porta "$PORTA" --ctx "$CTX" --prepara \
    || echo "  (la scheda video non è stata messa al lavoro: medagent hardware dice com'è fatto il PC)"
