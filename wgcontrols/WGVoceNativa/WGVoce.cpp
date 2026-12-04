// ============================================================================================
// WGVoce - il motore nativo del registratore per intonare la voce sulla canzone
// ============================================================================================
//
// Qui ci sono i calcoli pesanti, in C++; i modelli di intelligenza artificiale (separazione della voce dalla base e riconoscimento
// della melodia) li fa girare WinGabriel con ONNX Runtime, e questo motore prepara i loro ingressi e legge le loro uscite:
//
//  - WGV_Ricampiona: cambia la frequenza di campionamento (interpolazione sinc con finestra di Kaiser);
//  - WGV_MdxStft / WGV_MdxIstft: la trasformata del modello di separazione (MDX-Net, n_fft 7680, salto 1024, 256 quadri, 3072 bande),
//    con una FFT a radici miste (7680 = 2^9 * 3 * 5);
//  - WGV_MelRmvpe / WGV_DecodificaRmvpe: lo spettrogramma mel del modello della melodia (RMVPE, 16 kHz, n_fft 1024, salto 160,
//    128 bande da 30 a 8000 Hz) e la lettura della sua uscita (360 gradini da 20 centesimi) in hertz;
//  - WGV_CurvaCorrezione: l'altezza giusta per ogni momento della voce, presa dall'altezza vera del cantante (nella tua ottava) o,
//    dove lui non canta o si fa una seconda voce, dalle note della canzone; la correzione è morbida e lascia il vibrato;
//  - WGV_Intona: sposta l'altezza della voce vera con il TD-PSOLA (pezzetti di due periodi rimessi insieme più vicini o più lontani),
//    senza ricostruirla: il timbro resta quello registrato.
// ============================================================================================

#define _USE_MATH_DEFINES
#define NOMINMAX
#include <windows.h>
#include <cmath>
#include <vector>
#include <complex>
#include <algorithm>
#include <cstring>

typedef std::complex<double> cplx;

extern "C" int __stdcall WGV_Versione() { return 1; }

// ------------------------------------------------------------------ FFT a radici miste (2, 3, 5 e qualunque fattore primo)
namespace {

// la FFT ricorsiva di Cooley-Tukey generalizzata, con i fattori di rotazione presi da una tabella di N valori (N = lunghezza totale):
// per n con fattori piccoli (2, 3, 5) è veloce, e funziona per qualunque n
void FftRicorsiva(const cplx* in, cplx* out, int n, int passo, const std::vector<cplx>& w, int N, cplx* tmp) {
    if (n == 1) { out[0] = in[0]; return; }
    int r = 2;
    while (r * r <= n && n % r != 0) r++;
    if (n % r != 0) r = n;  // n primo: trasformata diretta
    int m = n / r;
    int scala = N / n;
    if (m == 1) {
        for (int k = 0; k < n; k++) {
            cplx s(0, 0);
            for (int j = 0; j < n; j++) s += in[j * passo] * w[((long long)j * k * scala) % N];
            tmp[k] = s;
        }
        for (int k = 0; k < n; k++) out[k] = tmp[k];
        return;
    }
    // r sotto-trasformate di lunghezza m, poi la ricombinazione
    for (int q = 0; q < r; q++) FftRicorsiva(in + q * passo, out + q * m, m, passo * r, w, N, tmp + n);
    for (int k = 0; k < m; k++) {
        for (int s = 0; s < r; s++) {
            cplx somma(0, 0);
            int indice = k + s * m;
            for (int q = 0; q < r; q++) somma += out[q * m + k] * w[((long long)q * indice * scala) % N];
            tmp[indice] = somma;
        }
    }
    for (int i = 0; i < n; i++) out[i] = tmp[i];
}

// segno -1 trasformata diretta, +1 inversa (senza dividere per n). Le tabelle si tengono per lunghezza e segno, una per filo.
void Fft(std::vector<cplx>& x, int segno) {
    static thread_local int ultimoN = 0, ultimoSegno = 0;
    static thread_local std::vector<cplx> tabella;
    static thread_local std::vector<cplx> uscita, lavoro;
    int N = (int)x.size();
    if (N != ultimoN || segno != ultimoSegno) {
        tabella.resize(N);
        for (int i = 0; i < N; i++) tabella[i] = cplx(cos(segno * 2.0 * M_PI * i / N), sin(segno * 2.0 * M_PI * i / N));
        ultimoN = N;
        ultimoSegno = segno;
    }
    uscita.resize(N);
    lavoro.resize((size_t)N * 2 + 64);
    FftRicorsiva(x.data(), uscita.data(), N, 1, tabella, N, lavoro.data());
    x.swap(uscita);
}

// finestra di Hann periodica (come torch.hann_window)
std::vector<double> Hann(int n) {
    std::vector<double> w(n);
    for (int i = 0; i < n; i++) w[i] = 0.5 - 0.5 * cos(2.0 * M_PI * i / n);
    return w;
}

// l'indice riflesso (come il pad "reflect" di torch), per i bordi della trasformata
inline int Riflesso(int i, int n) {
    if (n <= 1) return 0;
    while (i < 0 || i >= n) {
        if (i < 0) i = -i;
        if (i >= n) i = 2 * (n - 1) - i;
    }
    return i;
}

}  // namespace

// ------------------------------------------------------------------ cambio di frequenza
// y deve avere spazio per ny campioni; restituisce quanti ne ha scritti.
extern "C" int __stdcall WGV_Ricampiona(const float* x, int n, int da, int a, float* y, int ny) {
    if (!x || !y || n <= 0 || da <= 0 || a <= 0) return 0;
    const double rapporto = (double)a / da;
    const double taglio = std::min(1.0, rapporto) * 0.94;
    const int lati = 24;
    const double beta = 8.0;
    // la finestra di Kaiser, con la funzione di Bessel modificata
    auto I0 = [](double v) { double s = 1, t = 1; for (int k = 1; k < 30; k++) { t *= (v / (2 * k)) * (v / (2 * k)); s += t; } return s; };
    const double i0b = I0(beta);
    int scritti = (int)std::min<long long>(ny, (long long)floor(n * rapporto));
    for (int i = 0; i < scritti; i++) {
        double t = i / rapporto;
        int c = (int)floor(t);
        double s = 0, peso = 0;
        for (int k = c - lati + 1; k <= c + lati; k++) {
            if (k < 0 || k >= n) continue;
            double d = t - k;
            double arg = M_PI * d * taglio;
            double sinc = fabs(arg) < 1e-9 ? 1.0 : sin(arg) / arg;
            double z = d / lati;
            double finestra = fabs(z) >= 1 ? 0 : I0(beta * sqrt(1 - z * z)) / i0b;
            double h = taglio * sinc * finestra;
            s += x[k] * h;
            peso += h;
        }
        y[i] = (float)(peso != 0 ? s * taglio / peso : 0);
    }
    return scritti;
}

// ------------------------------------------------------------------ la trasformata di MDX-Net
static const int MDX_NFFT = 7680, MDX_HOP = 1024, MDX_T = 256, MDX_F = 3072;

// sx, dx: MDX_HOP * (MDX_T - 1) campioni ciascuno (261120). uscita: [4][3072][256] (sx reale, sx immaginaria, dx reale, dx immaginaria).
extern "C" int __stdcall WGV_MdxStft(const float* sx, const float* dx, float* uscita) {
    if (!sx || !dx || !uscita) return 0;
    const int n = MDX_HOP * (MDX_T - 1);
    const int meta = MDX_NFFT / 2;
    std::vector<double> w = Hann(MDX_NFFT);
    std::vector<cplx> buf(MDX_NFFT);
    for (int canale = 0; canale < 2; canale++) {
        const float* x = canale == 0 ? sx : dx;
        for (int t = 0; t < MDX_T; t++) {
            int inizio = t * MDX_HOP - meta;
            for (int i = 0; i < MDX_NFFT; i++) buf[i] = cplx(x[Riflesso(inizio + i, n)] * w[i], 0);
            Fft(buf, -1);
            for (int f = 0; f < MDX_F; f++) {
                uscita[((canale * 2 + 0) * MDX_F + f) * MDX_T + t] = (float)buf[f].real();
                uscita[((canale * 2 + 1) * MDX_F + f) * MDX_T + t] = (float)buf[f].imag();
            }
        }
    }
    return 1;
}

// l'inversa: ingresso [4][3072][256], uscita sx e dx di 261120 campioni (le bande sopra 3072 valgono zero, come nel modello).
extern "C" int __stdcall WGV_MdxIstft(const float* ingresso, float* sx, float* dx) {
    if (!ingresso || !sx || !dx) return 0;
    const int n = MDX_HOP * (MDX_T - 1);
    const int meta = MDX_NFFT / 2;
    const int lungo = n + MDX_NFFT;
    std::vector<double> w = Hann(MDX_NFFT);
    std::vector<cplx> buf(MDX_NFFT);
    for (int canale = 0; canale < 2; canale++) {
        std::vector<double> somma(lungo, 0.0), pesi(lungo, 0.0);
        for (int t = 0; t < MDX_T; t++) {
            std::fill(buf.begin(), buf.end(), cplx(0, 0));
            for (int f = 0; f < MDX_F; f++) {
                buf[f] = cplx(ingresso[((canale * 2 + 0) * MDX_F + f) * MDX_T + t], ingresso[((canale * 2 + 1) * MDX_F + f) * MDX_T + t]);
            }
            // lo spettro di un segnale reale è simmetrico
            for (int f = 1; f < meta; f++) buf[MDX_NFFT - f] = std::conj(buf[f]);
            Fft(buf, 1);
            int inizio = t * MDX_HOP;
            for (int i = 0; i < MDX_NFFT; i++) {
                somma[inizio + i] += buf[i].real() / MDX_NFFT * w[i];
                pesi[inizio + i] += w[i] * w[i];
            }
        }
        float* y = canale == 0 ? sx : dx;
        for (int i = 0; i < n; i++) {
            double p = pesi[i + meta];
            y[i] = (float)(p > 1e-10 ? somma[i + meta] / p : 0.0);
        }
    }
    return 1;
}

// ------------------------------------------------------------------ lo spettrogramma mel di RMVPE
static const int RM_NFFT = 1024, RM_HOP = 160, RM_MEL = 128;

static double HzMel(double f) { return 2595.0 * log10(1.0 + f / 700.0); }
static double MelHz(double m) { return 700.0 * (pow(10.0, m / 2595.0) - 1.0); }

// Quanti quadri escono da n campioni a 16 kHz (prima del riempimento a multipli di 32).
extern "C" int __stdcall WGV_QuadriRmvpe(int n) { return n / RM_HOP + 1; }

// mel: spazio per 128 * colonne valori, con colonne >= quadri; ogni riga è una banda, i quadri oltre quelli veri valgono zero.
extern "C" int __stdcall WGV_MelRmvpe(const float* x, int n, float* mel, int colonne) {
    if (!x || !mel || n <= 0) return 0;
    const int quadri = n / RM_HOP + 1;
    if (colonne < quadri) return 0;
    const int bins = RM_NFFT / 2 + 1;
    // i filtri mel come librosa (htk, normalizzazione "slaney")
    std::vector<double> punti(RM_MEL + 2);
    double m0 = HzMel(30.0), m1 = HzMel(8000.0);
    for (int i = 0; i < RM_MEL + 2; i++) punti[i] = MelHz(m0 + (m1 - m0) * i / (RM_MEL + 1));
    std::vector<std::vector<double>> filtri(RM_MEL, std::vector<double>(bins, 0.0));
    for (int m = 0; m < RM_MEL; m++) {
        double enorm = 2.0 / (punti[m + 2] - punti[m]);
        for (int k = 0; k < bins; k++) {
            double f = 16000.0 * k / RM_NFFT;
            double basso = (f - punti[m]) / (punti[m + 1] - punti[m]);
            double alto = (punti[m + 2] - f) / (punti[m + 2] - punti[m + 1]);
            filtri[m][k] = std::max(0.0, std::min(basso, alto)) * enorm;
        }
    }
    std::memset(mel, 0, sizeof(float) * (size_t)RM_MEL * colonne);
    std::vector<double> w = Hann(RM_NFFT);
    std::vector<cplx> buf(RM_NFFT);
    std::vector<double> modulo(bins);
    for (int t = 0; t < quadri; t++) {
        int inizio = t * RM_HOP - RM_NFFT / 2;
        for (int i = 0; i < RM_NFFT; i++) buf[i] = cplx(x[Riflesso(inizio + i, n)] * w[i], 0);
        Fft(buf, -1);
        for (int k = 0; k < bins; k++) modulo[k] = std::abs(buf[k]);
        for (int m = 0; m < RM_MEL; m++) {
            double s = 0;
            for (int k = 0; k < bins; k++) if (filtri[m][k] != 0) s += filtri[m][k] * modulo[k];
            mel[(size_t)m * colonne + t] = (float)log(std::max(s, 1e-5));
        }
    }
    return quadri;
}

// salienza: [quadri][360]; f0: quadri valori in hertz (0 dove non c'è voce intonata)
extern "C" int __stdcall WGV_DecodificaRmvpe(const float* salienza, int quadri, float soglia, float* f0) {
    if (!salienza || !f0) return 0;
    for (int t = 0; t < quadri; t++) {
        const float* s = salienza + (size_t)t * 360;
        int c = 0;
        for (int i = 1; i < 360; i++) if (s[i] > s[c]) c = i;
        if (s[c] <= soglia) { f0[t] = 0; continue; }
        double somma = 0, pesi = 0;
        for (int i = std::max(0, c - 4); i <= std::min(359, c + 4); i++) {
            double cents = 20.0 * i + 1997.3794084376191;
            somma += s[i] * cents;
            pesi += s[i];
        }
        double cents = pesi > 0 ? somma / pesi : 0;
        f0[t] = (float)(10.0 * pow(2.0, cents / 1200.0));
    }
    return quadri;
}

// ------------------------------------------------------------------ la curva di correzione
namespace {

inline double Midi(double hz, double accordatura) { return 69.0 + 12.0 * log2(hz / 440.0) - accordatura / 100.0; }
inline double Hz(double midi, double accordatura) { return 440.0 * pow(2.0, (midi - 69.0 + accordatura / 100.0) / 12.0); }

// la differenza tra due note ridotta a meno di mezz'ottava (-6, +6]
inline double SenzaOttava(double d) { d = fmod(d, 12.0); if (d > 6) d -= 12; if (d <= -6) d += 12; return d; }

double Mediana(std::vector<double> v) {
    if (v.empty()) return 0;
    std::nth_element(v.begin(), v.begin() + v.size() / 2, v.end());
    return v[v.size() / 2];
}

// la nota ammessa più vicina (note: 12 valori, da Do; tutte zero = tutte ammesse)
double NotaAmmessa(double m, const int* note) {
    bool qualcuna = false;
    for (int i = 0; i < 12; i++) if (note && note[i]) qualcuna = true;
    double migliore = floor(m + 0.5);
    if (!qualcuna) return migliore;
    double distanza = 99;
    for (int k = (int)floor(m) - 6; k <= (int)floor(m) + 6; k++) {
        int pc = ((k % 12) + 12) % 12;
        if (!note[pc]) continue;
        if (fabs(k - m) < distanza) { distanza = fabs(k - m); migliore = k; }
    }
    return migliore;
}

// il centro di una curva d'altezza: la media dei quadri intonati vicini (±meta quadri), senza il vibrato
std::vector<double> Centro(const std::vector<double>& m, int meta) {
    int n = (int)m.size();
    std::vector<double> c(n, 0.0);
    for (int t = 0; t < n; t++) {
        if (m[t] <= 0) continue;
        double s = 0; int k = 0;
        for (int q = std::max(0, t - meta); q <= std::min(n - 1, t + meta); q++) if (m[q] > 0 && fabs(m[q] - m[t]) < 1.5) { s += m[q]; k++; }
        c[t] = k > 0 ? s / k : m[t];
    }
    return c;
}

}  // namespace

// f0voce, f0cantante: quadri da 10 ms (0 dove non c'è voce); note: le 12 note della canzone; accordatura: in centesimi;
// forza: 0-1 (quanto si porta sulla nota); vibrato: 0-1 (quanto vibrato tenere); f0nuovo: il risultato (0 dove non si tocca).
//
// La voce segue l'altezza vera del cantante (il suo centro, senza vibrato), non la nota arrotondata: chi canta dal vivo sta spesso a
// metà tra due note, e arrotondare farebbe sbagliare di un semitono. Per ogni frase della voce si cerca quanto si è in ritardo sul
// cantante (fino a 400 ms) e in che ottava si canta; dove lui tace, o si fa una seconda voce, si va alla nota della canzone più vicina.
// Restituisce quante frasi sono state corrette.
extern "C" int __stdcall WGV_CurvaCorrezione(const float* f0voce, const float* f0cantante, int quadri, const int* note,
                                            double accordatura, double forza, double vibrato, float* f0nuovo) {
    if (!f0voce || !f0nuovo || quadri <= 0) return 0;
    std::vector<double> mv(quadri, 0), mc(quadri, 0);
    for (int t = 0; t < quadri; t++) {
        mv[t] = f0voce[t] > 40 ? Midi(f0voce[t], accordatura) : 0;
        mc[t] = (f0cantante && f0cantante[t] > 40) ? Midi(f0cantante[t], accordatura) : 0;
        f0nuovo[t] = 0;
    }
    // i centri, a 150 ms: senza vibrato
    std::vector<double> cv = Centro(mv, 7), cc = Centro(mc, 7);
    std::vector<double> correzione(quadri, 0);
    std::vector<char> toccato(quadri, 0);
    int frasi = 0;
    int t = 0;
    while (t < quadri) {
        if (mv[t] <= 0) { t++; continue; }
        // una frase: quadri intonati di seguito (si tollerano buchi fino a 50 ms)
        int fine = t;
        while (true) {
            int prossimo = fine + 1;
            while (prossimo < quadri && prossimo - fine <= 5 && mv[prossimo] <= 0) prossimo++;
            if (prossimo < quadri && mv[prossimo] > 0 && prossimo - fine <= 5) fine = prossimo; else break;
        }
        int lunghezza = fine - t + 1;
        if (lunghezza >= 8) {
            // il ritardo sul cantante: quello che fa coincidere meglio le due voci, a meno dell'ottava
            int ritardoMigliore = 0;
            double erroreMigliore = 99;
            int confrontati = 0;
            for (int rit = 0; rit <= 40; rit += 2) {
                std::vector<double> diff;
                for (int k = t; k <= fine; k++) {
                    int j = k - rit;
                    if (mv[k] > 0 && j >= 0 && cc[j] > 0) diff.push_back(fabs(SenzaOttava(cv[k] - cc[j])));
                }
                if ((int)diff.size() * 3 < lunghezza) continue;
                double e = Mediana(diff) + rit * 0.003;
                if (e < erroreMigliore) { erroreMigliore = e; ritardoMigliore = rit; confrontati = (int)diff.size(); }
            }
            bool segueCantante = confrontati > 0 && erroreMigliore < 1.6;
            int ottava = 0;
            if (segueCantante) {
                std::vector<double> diff, pura;
                for (int k = t; k <= fine; k++) {
                    int j = k - ritardoMigliore;
                    if (mv[k] > 0 && j >= 0 && cc[j] > 0) { diff.push_back(SenzaOttava(cv[k] - cc[j])); pura.push_back(cv[k] - cc[j]); }
                }
                double d = fabs(Mediana(diff));
                // una seconda voce (a una terza, una quarta o una quinta dal cantante): si resta su quella
                if (d >= 2.6 && d <= 5.4) segueCantante = false;
                ottava = (int)floor(Mediana(pura) / 12.0 + 0.5);
            }
            for (int k = t; k <= fine; k++) {
                if (mv[k] <= 0) continue;
                double bersaglio = NotaAmmessa(cv[k], note);
                if (segueCantante) {
                    // il cantante al ritardo trovato; se lì è lontano più di 80 centesimi si è in un cambio di nota (uno dei due arriva
                    // prima), e si prende l'altezza del cantante più vicina lì intorno, per non tirare la voce sulla nota sbagliata
                    int j0 = k - ritardoMigliore;
                    double vicino = (j0 >= 0 && cc[j0] > 0) ? cc[j0] + 12.0 * ottava : 99;
                    if (fabs(vicino - cv[k]) > 0.8) {
                        for (int j = j0 - 6; j <= k + 3; j++) {
                            if (j < 0 || j >= quadri || cc[j] <= 0) continue;
                            double candidato = cc[j] + 12.0 * ottava;
                            if (fabs(candidato - cv[k]) < fabs(vicino - cv[k])) vicino = candidato;
                        }
                    }
                    if (fabs(vicino - cv[k]) <= 1.2) bersaglio = vicino;
                }
                // mai più di un semitono e mezzo: oltre, la voce sta facendo un'altra nota, e si lascia dov'è
                double d = bersaglio - cv[k];
                if (fabs(d) > 1.5) d = 0;
                // nuova altezza: il centro portato verso il bersaglio, più il vibrato della voce (quanto se ne vuole tenere)
                double nuova = cv[k] + d * forza + (mv[k] - cv[k]) * vibrato;
                correzione[k] = nuova - mv[k];
                toccato[k] = 1;
            }
            frasi++;
        }
        t = fine + 1;
    }
    // la correzione si ammorbidisce (50 ms), così non ci sono scalini
    for (int k = 0; k < quadri; k++) {
        if (!toccato[k] || mv[k] <= 0) continue;
        double s = 0; int c = 0;
        for (int q = std::max(0, k - 2); q <= std::min(quadri - 1, k + 2); q++) if (toccato[q]) { s += correzione[q]; c++; }
        f0nuovo[k] = (float)Hz(mv[k] + s / c, accordatura);
    }
    return frasi;
}

// ------------------------------------------------------------------ lo spostamento dell'altezza (TD-PSOLA)
//
// Come fanno i correttori d'intonazione: la voce vera si taglia in pezzetti di due periodi e si rimettono insieme più vicini (nota
// più alta) o più lontani (nota più bassa), senza cambiare la durata. Ogni pezzetto è voce vera, non ricostruita: il timbro delle
// vocali resta quello, e non c'è suono metallico.
//
// I segni di periodo (dove si taglia) stanno esattamente un periodo l'uno dall'altro, seguendo l'altezza misurata campione per
// campione: così due pezzetti vicini sono la stessa onda spostata di un periodo, e rimessi insieme non si disturbano. I segni dove si
// incolla seguono allo stesso modo l'altezza nuova; dove l'altezza non cambia coincidono con quelli d'analisi, e la voce esce identica.
namespace {

// l'altezza al campione i, interpolata tra i quadri da 10 ms (0 dove non c'è voce intonata)
inline double AltezzaAl(const float* f, int quadri, int perQuadro, int i) {
    int q = std::min(quadri - 1, i / perQuadro);
    if (f[q] <= 40) return 0;
    double u = (i - perQuadro * 0.5) / perQuadro;
    int q0 = (int)floor(u);
    double fr = u - q0;
    int qa = std::max(0, std::min(quadri - 1, q0)), qb = std::max(0, std::min(quadri - 1, q0 + 1));
    double a = f[qa], b = f[qb];
    if (a <= 40) return b > 40 ? b : f[q];
    if (b <= 40) return a;
    return a * pow(b / a, fr);
}

// i segni: un segno ogni volta che la fase (somma di altezza / fs) passa un intero; dove non c'è voce intonata si va a 200 Hz
std::vector<double> Segni(const std::vector<double>& altezza, int fs) {
    std::vector<double> segni;
    double fase = 0;
    for (int i = 0; i < (int)altezza.size(); i++) {
        double passo = altezza[i] / fs;
        double prima = fase;
        fase += passo;
        if (floor(fase) > floor(prima)) segni.push_back(i + (floor(fase) - prima) / passo);
    }
    return segni;
}

inline float Campione(const float* x, int n, double pos) {
    int i = (int)floor(pos);
    if (i < 0 || i + 1 >= n) return (i >= 0 && i < n) ? x[i] : 0.f;
    double fr = pos - i;
    return (float)(x[i] * (1 - fr) + x[i + 1] * fr);
}

}  // namespace

// x: la voce (mono, n campioni a fs hertz); f0 e f0nuovo: un valore ogni 10 ms (quadri). y: la voce intonata (n campioni).
// Restituisce quanti segni di periodo ha usato, -1 se c'è stato un errore.
extern "C" int __stdcall WGV_Intona(const float* x, int n, int fs, const float* f0, const float* f0nuovo, int quadri, float* y) {
    try {
        if (!x || !y || !f0 || !f0nuovo || n <= 0 || quadri <= 0) return -1;
        const int perQuadro = fs / 100;
        // l'altezza d'analisi e quella nuova, campione per campione
        std::vector<double> analisi(n), sintesi(n);
        for (int i = 0; i < n; i++) {
            double fa = AltezzaAl(f0, quadri, perQuadro, i);
            double fn = AltezzaAl(f0nuovo, quadri, perQuadro, i);
            double r = (fa > 40 && fn > 40) ? std::max(0.5, std::min(2.0, fn / fa)) : 1.0;
            if (fa <= 40) fa = 200;
            analisi[i] = fa;
            sintesi[i] = fa * r;
        }
        std::vector<double> segniA = Segni(analisi, fs), segniS = Segni(sintesi, fs);
        int m = (int)segniA.size();
        if (m < 3 || segniS.empty()) { std::memcpy(y, x, sizeof(float) * n); return 0; }
        std::vector<double> somma(n, 0.0), pesi(n, 0.0);
        // ogni segno d'incollo prende il pezzetto del segno d'analisi più vicino nel tempo, così la durata non cambia
        int indice = 0;
        for (double t : segniS) {
            while (indice + 1 < m && fabs(segniA[indice + 1] - t) <= fabs(segniA[indice] - t)) indice++;
            double centro = segniA[indice];
            double periodo = fs / analisi[std::max(0, std::min(n - 1, (int)centro))];
            int da = (int)ceil(t - periodo), a = (int)floor(t + periodo);
            for (int d = std::max(0, da); d <= std::min(n - 1, a); d++) {
                double k = d - t;
                double w = 0.5 + 0.5 * cos(M_PI * k / periodo);
                somma[d] += Campione(x, n, centro + k) * w;
                pesi[d] += w;
            }
        }
        // dove non si sposta niente (consonanti, respiri, silenzi, note già giuste) resta la voce registrata, identica: il PSOLA
        // entra solo nei quadri da spostare, allargati di 20 ms, con dissolvenze di 10 ms
        std::vector<float> sposta(quadri, 0.f);
        for (int q = 0; q < quadri; q++) {
            if (f0[q] > 40 && f0nuovo[q] > 40 && fabs(log2((double)f0nuovo[q] / f0[q])) > 0.003) {
                for (int k = std::max(0, q - 2); k <= std::min(quadri - 1, q + 2); k++) sposta[k] = 1.f;
            }
        }
        std::vector<float> peso(n, 0.f);
        for (int i = 0; i < n; i++) peso[i] = sposta[std::min(quadri - 1, i / perQuadro)];
        // dissolvenze: media mobile di 10 ms sul peso
        {
            int meta = perQuadro / 2;
            std::vector<double> cumulata(n + 1, 0.0);
            for (int i = 0; i < n; i++) cumulata[i + 1] = cumulata[i] + peso[i];
            for (int i = 0; i < n; i++) {
                int a = std::max(0, i - meta), b = std::min(n, i + meta + 1);
                peso[i] = (float)((cumulata[b] - cumulata[a]) / (b - a));
            }
        }
        for (int i = 0; i < n; i++) {
            double p = pesi[i] > 0.15 ? somma[i] / pesi[i] : x[i];
            y[i] = (float)(peso[i] * p + (1.0 - peso[i]) * x[i]);
        }
        return m;
    } catch (...) {
        return -1;
    }
}
