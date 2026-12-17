# Local measurements and checks made in this session (17 December 2026)

These are first-hand measurements and observations, not web research. They are the only numbers in
these notes that compare our own engine with llama.cpp on the same machine and request.

## Machine
- Cloud container: 4-core Intel Xeon (AVX2, AVX-512F, AVX-512 VNNI, AVX-VNNI), 15 GB RAM, no GPU, slow virtual disk.

## Same request, same weights, CPU only: llama.cpp versus our engine
- Request: the package's "referto" job (system prompt + task + a lab report), 913-915 prompt tokens,
  96 generated tokens, temperature 0. Weights: MedGemma 2 E4B, Unsloth UD-Q4_K_XL GGUF (5.1 GB).
- llama.cpp, commit 3c7ab9a of 17 December 2026 (version string 1.2.0-dev), built from source for CPU
  with native flags (so it can use AVX-512/VNNI): prompt read at 100.5 tokens/s (9.1 s), generation
  5.47 tokens/s. With default settings the model reasoned ("thinking" channel) for almost all of the
  96 tokens: llama-server enables reasoning by default; our engine does not for a request without tools.
- Our engine (fork of Colibri, `gemma4`, commit 7aaac837, AVX2 kernels): prompt read at 55.3 tokens/s
  (16.5 s), generation 7.3 tokens/s.
- Reading: on CPU llama.cpp reads the prompt about 1.8x faster, our engine writes about 1.3x faster.
  For a long answer (300-600 tokens) after a 900-token prompt our engine finishes first; for a long
  prompt and a short answer llama.cpp does.

## Earlier measurements of our engine (from the project's notes)
- Ryzen 7 5800X3D (8 Zen 3 cores, dual-channel DDR4, 64 GB), Windows, AVX2 engine: E4B reads 55.6
  tokens/s and writes 6.4-7.2 tokens/s with 7 threads (weights read at about 31 GB/s, close to what
  that DDR4 gives); the 26B-A4B with all 128 experts per layer in RAM (14.5 GB) writes 4.5-4.6 tokens/s.
- The 4-core container, 26B-A4B with experts read from disk on demand: 1.8 / 2.2 / 3.3 tokens/s with
  16 / 32 / 64 experts per layer cached in RAM (4.3 / 6.0 / 9.3 GB of RAM).
- MacBook M5 Pro (18 cores, 48 GB), CPU only with NEON kernels: E4B writes 10.4 tokens/s.
- Our engine has features llama-server does not have in the same form: the state at the end of the
  system turn saved to disk and reloaded in 0.05 s (a new session skips re-reading ~1,200 tokens), a
  cap on reasoning tokens, a stop for looping turns, a decode thread team chosen by measurement.

## What the llama-server binary of 17 December 2026 actually offers (read from its --help)
- `--fit on` and `-ngl auto` are the defaults; `--fit-target` (default 1024 MiB margin per device), `--fit-ctx` (default 4096).
- MoE: `--cpu-moe`, `--n-cpu-moe N`, and a MoE cache: `--moe-cache-mib N` (GPU cache for the experts
  kept in host memory), `--moe-cache-cpu-share F`, `--moe-cache-fit` (picks expert placement, cache
  size, load mode, threads and batch sizes from free memory). docs/moe-cache.md in the repository says
  that when the model does not fit in RAM the cache reads experts with direct I/O (unbuffered
  overlapped reads on Windows) instead of page faults.
- Dense models: `--n-cpu-ffn N` keeps the FFN weights of the first N layers on the CPU.
- `--lazy-mode [on|auto|off]`: on-demand reading of per-layer embedding tables from disk (auto: only for tensors larger than 4 GiB).
- `--load-mode [auto|none|mmap|mlock|mmap+mlock|dio]`.
- `--reasoning-budget N` is a real token budget (N>0), plus `--reasoning-budget-message`.
- `--sleep-idle-seconds`, `--slot-save-path`, `--cache-ram` (default 8192 MiB), router mode
  (`--models-dir`, `--models-preset`, `--models-max`, `--models-memory-margin`), `--no-ui`, `--api-key`.
- At startup it prints: "security: no API key is set and CORS allows all origins". On a doctor's PC a
  web page open in the browser could therefore call a llama-server listening on 127.0.0.1 unless an
  API key is set (and the `/slots` endpoint is disabled): a launcher must generate a key per start.

## A memory-bandwidth probe in pure Python
- Threads that `ctypes.memmove` 128 MB blocks (ctypes releases the interpreter lock) measure 51-55 GB/s
  on this Xeon with 4 threads and scale with thread count (12.6 / 27.4 / 51.2 GB/s for 1 / 2 / 4
  threads): usable as a two-second, dependency-free predictor of CPU generation speed before any
  model is downloaded.
