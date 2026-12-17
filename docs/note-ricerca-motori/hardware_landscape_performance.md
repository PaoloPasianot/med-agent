# Hardware landscape of Italian/European office and GP-practice PCs (December 2026) and local LLM speed per hardware class

**How to read these notes (evidence quality).** State of 17 December 2026. This session could open only GitHub pages directly; every other host (StatCounter, Google, Intel, vendor sites, blogs, arXiv) was blocked by the session's network policy, so those facts come from search-engine result summaries, not from a full read of the page. Each finding is tagged **(D)** = page read directly, or **(S)** = search summary only (check the page before quoting it in a final document). Even (D) tables were transcribed by an automatic page reader, so spot-check key cells. "Measured" always means measured by the cited third party, never by us. Our own two CPU-only measurements (given in the brief) are used only as calibration in the Inferences.

Two quantities are used throughout: **bytes read per generated token** — E4B about 3.3 GB; 26B-A4B about 2.9 GB dense + 8/128 x 14.5 GB = 0.9 GB of experts = about 3.8 GB (from the brief; one expert is about 3.8 MB) — and the **benchmark proxy** most public tables use: Llama 2 7B Q4_0, a 3.56 GiB (3.83 GB) file read once per token ([llama.cpp SYCL thread](https://github.com/ggml-org/llama.cpp/discussions/23313)) (D). "pp" = prompt processing tokens/s, "tg" = generation tokens/s.

## 1. Installed base: what office / small-practice PCs in Italy and Europe look like in December 2026

### Takeaway
No source describes the PCs of Italian general practitioners directly; the fleet must be inferred from OS shares, sales mix and vendor requirements. The picture is: about a quarter of Italian Windows PCs still on Windows 10 (old or ineligible hardware), a large middle of 2019-2024 Windows 11 machines with 8-16 GB and only an Intel/AMD integrated GPU, a thin top layer of NPU "AI PCs" (few of them true Copilot+), very few discrete GPUs or Arm machines, and practice software whose stated minimum is still 8 GB of RAM. The 2026 memory crisis is pushing *new* mainstream PCs back to 8 GB.

### Cited Findings

**Windows 10 versus 11 (proxy for machine age)**
- Italy, StatCounter, all Windows versions: June 2026 Win11 65.29% / Win10 31.09%; August 2026 Win11 67.54% / Win10 30.15%; desktop only, May 2026: Win11 65.19% / Win10 31.02% — [StatCounter Italy](https://gs.statcounter.com/windows-version-market-share/desktop/italy) (S)
- Italy, October 2026: Win11 73.3% / Win10 26.38%; Europe, September 2026: Win11 74.5% / Win10 24.7% (web page views, not a device census; the search tool noted that sources do not fully agree on the Italian figure) — [StatCounter Italy, all platforms](https://gs.statcounter.com/windows-version-market-share/all/italy); [secondary compilation](https://licendi.com/en/blog/estadisticas-uso-windows-2026/) (S)
- Fraunhofer Austria (study commissioned by refurbed, 2026): about 74 million Windows 10 devices in the EU27 on 1 January 2026; about 41 million (about 55%) expected to stay on Windows 10; the blockers are mainly CPU generation and TPM 2.0, not RAM or storage; in the business segment only about 2.8% of Windows 10 devices technically cannot upgrade — [Fraunhofer Austria](https://www.fraunhofer.at/de/presse/news/refurbed---whitepaper---vorzeitig-ausgemustert---auswirkungen-de.html); [borncity](https://borncity.com/news/windows-10-41-millionen-eu-rechner-koennen-nicht-auf-windows-11-wechseln/) (S)
- Italy's share of those 41 million: 5.47 million PCs (13.3%), as reported by Italian press in October 2026; I could not confirm the number against the whitepaper's country table — [businessonline.it](https://www.businessonline.it/news/milioni-di-pc-verso-la-discarica-o-verso-una-seconda-vita-il-bivio-che-litalia-si-trova-davanti-con-windows-10_n88998.html); [sbircialanotizia.it](https://www.sbircialanotizia.it/articoli/2026/10/23/chromeos-flex-pc-vcb0d/) (S)
- Windows 10 keeps receiving security updates until October 2027 (extended programme), so these machines stay in use — [borncity](https://borncity.com/news/windows-10-microsoft-liefert-sicherheitsupdates-noch-bis-oktober-2027/) (S)
- Omdia, October 2025 (global): "a significant portion" of the Windows installed base is still on Windows 10 or on a PC five or more years old — [Omdia via BusinessWire](https://www.businesswire.com/news/home/20251009561401/en/Omdia-Global-PC-market-grew-7-in-Q3-2025-as-Windows-10-end-of-service-deadline-nears) (S)
- Windows 11 itself requires only 4 GB RAM, 64 GB storage, a 2-core 64-bit CPU on Microsoft's supported list and TPM 2.0 — [Microsoft](https://www.microsoft.com/it-it/windows/windows-11-specifications?r=1) (S)

**What was sold recently (the new end of the fleet)**
- CONTEXT (European distribution sell-through): AI-capable notebooks about 40% of European laptop sales in Q4 2024, of which only about 5% were Copilot+ PCs (priced 57% above the average notebook); AI-capable PCs about 44% of units through European distribution over 2025; one release puts Copilot+ at 15% of AI-capable notebook units; commercial 46% AI-capable versus consumer 29% — [The Register, Feb 2025](https://www.theregister.com/2025/02/06/ai_copilot_pc_sales/); [ChannelWeb](https://channelweb.co.uk/news/2025/context-ai-pcs); [IT Brief UK](https://itbrief.co.uk/story/european-pc-market-surges-as-windows-10-deadline-boosts-ai-sales) (S)
- Forecasts (global, not Europe): Canalys/Omdia (Nov 2025) half of 2026 shipments "AI-ready"; Counterpoint about 59% "AI-advanced" in 2026 versus 39% in 2025 — [Dutch IT Channel](https://www.dutchitchannel.nl/research/717607/canalys-helft-van-alle-geleverde-pcs-in-2026-ai-geschikt); [Counterpoint](https://counterpointresearch.com/en/reports/ai-advanced-pcs-to-surpass-half-of-global-shipments-in-2026) (S)
- After the 2025 Windows 10 refresh the market collapsed: IDC preliminary Q3 2026 global shipments -20.1% year on year (62.7 million); IDC forecast (December 2026) -13.9% for 2026 and -11.2% for 2027; average selling prices +17% in 2026; IDC notes a marked fall in Italy's consumer segment — [hwupgrade.it](https://www.hwupgrade.it/news/mercato/mercato-pc-in-crisi-nera-secondo-idc-nel-2026-atteso-un-crollo-record_154366.html); [windowsblogitalia.com](https://www.windowsblogitalia.com/2026/12/mercato-pc-vendite-2026/) (S)
- CONTEXT, Europe 2026: desktop units -8.7% in Q2 and almost -39% in September; notebook units -3% in early Q2 while revenue rose 12% (higher prices); distribution carries about 71% of business PC sales in Italy — [ChannelLife](https://channellife.co.uk/story/europe-s-pc-market-faces-affordability-squeeze-context-says); [ChannelCity.it](https://www.channelcity.it/news/32482/context-in-europa-si-spende-di-piu-per-i-notebook-ma-se-ne-vendono-meno.html) (S)
- Windows on Arm: TrendForce projection (June 2026) 1.2% of notebooks in 2025 and 3.2% in 2026. Arm's "about 20% of PC shipments" (Nov 2026) includes Macs and Chromebooks — [savviest.news](https://savviest.news/article/arm-laptops-surge/) (S)
- Discrete GPUs: Jon Peddie Research Q1 2026 projects discrete-GPU penetration in PCs at about 12% over the next five years; notebooks were 78% of the client CPU mix in Q2 2026. No commercial-versus-consumer split found — [JPR](https://www.jonpeddie.com/news/q126-pc-gpu-shipments-decreased-by-7-5-from-last-quarter-quarter-following-seasonality-but-still-down-from-historical-average/); [xenospectrum](https://xenospectrum.com/en/gpu-shipments-q2-2026-notebook-growth/) (S)
- Steam Hardware Survey, November 2026 (**gamers only, an upper bound for office PCs**): 16 GB RAM 41.39%, 32 GB 37.38%; most common GPUs RTX 5070 (3.68%) and RTX 3060 (3.57%) — [Guru3D](https://www.guru3d.com/story/steam-hardware-survey-shows-rtx-5070-as-its-most-common-gpu/); [TechPowerUp](https://www.techpowerup.com/355460/steam-hardware-survey-rtx-5070-retakes-top-spot-as-linux-keeps-climbing) (S)

**The 2025-2026 memory crisis and RAM configurations**
- TrendForce: PC DRAM contract prices +105-110% in Q1 2026, +18-23% in Q3 2026, +13-18% forecast for Q4 2026; Korean suppliers plan to cut PC DRAM output by more than 20% in 2027 — [The Register](https://www.theregister.com/2026/02/02/dram_prices_expected_to_double/); [cryptobriefing](https://cryptobriefing.com/trendforce-pc-dram-prices-rise-4q26/); [Guru3D](https://www.guru3d.com/story/dram-and-nand-contract-prices-forecast-to-rise-as-much-as-in-q4-2026/) (S)
- TrendForce: notebook makers are downgrading mainstream models from 16 GB to 8 GB; mid-range shipments lean to 8 GB, high-end centres on 16 GB; Dell raised prices 15-20% in December 2025, Lenovo from January 2026 — [TrendForce](https://www.trendforce.com/news/2025/12/05/exclusive-memory-crunch-hits-pcs-dell-hikes-prices-15-20-mid-december-lenovo-from-january-2026/); [PCWorld](https://www.pcworld.com/article/3011633/memory-crunch-mid-range-laptops-may-slide-back-to-8gb-ram-analyst-warns.html) (S)
- ASUS co-CEO, Q3 2026 earnings call: some budget and mid-range PCs may ship with 8 GB instead of 16 GB; 2026 examples at 8 GB: Dell XPS 13 and Acer Swift Air 14 at $699 — [PC Guide](https://www.pcguide.com/news/asus-executive-says-budget-pcs-may-be-downgraded-from-16gb-ram-to-8gb-as-memory-crisis-continues/); [thenerdfeed](https://thenerdfeed.com/8gb-ram-laptops-return-memory-crisis-2026/) (S)

**Requirements published by Italian practice-software vendors**
- Millewin (Millennium), official page read December 2026: single workstation or client: Windows 11, minimum 8 GB RAM, 16 GB recommended; a row of the page reads "Windows 11 - processor minimum i5 - RAM 16/24 GB"; server: minimum i3 with 8-16 GB, larger sites i5/16 GB or Xeon/16-32 GB; networks with more than three concurrent users: 64-bit Windows with at least 16 GB; SSD recommended for the server — [millewin.it](https://millewin.it/prodotti-2/millewin/caratteristiche-tecniche/) (S)
- Millewin manual 20.0.35: Windows 10 with 8 GB (16 recommended) still admitted; manuals up to 20.0.22 listed Windows 10, i3/dual-core and 4 GB; Millewin is Windows-only (Intel Macs need a Windows partition) — [manual 20.0.35](https://download.millewin.it/files/Documenti/MANUALI/20_0_35/Annex%203.3.1%20Millewin_User%20Manual_%2020.0.35_rev8.pdf); [manual 20.0.22](https://download.millewin.it/files/Documenti/MANUALI/20_0_22/Annex%203.3.1%20Millewin_User%20Manual_%2020.0.22_rev6.pdf) (S)
- Medico2000 V6 (Mediatec): Windows 11, quad-core 2.0 GHz or better, 8 GB RAM, 50 GB free disk, 1280x1024; server: quad-core 3.0 GHz, 8 GB, 10 GB free per doctor — [Mediatec FAQ](https://faq.mediatec.it/docs/quali-sono-i-requisiti-minimi-per-poter-installare-medico2000-v6) (S)
- Other Italian medical software: MedMaker client 4 GB minimum / 16 GB recommended; CGM CRS-SISS module 2 GB RAM and a 2.5 GHz Core 2 Duo (dated document) — [MedMaker](https://www.medmaker.it/requisiti-hardware-e-software/); [CGM](https://support.compugroupmedical.it/pdf/cgm_crs-siss.pdf) (S)

**Who the users are**
- Italian GPs fell from 45,382 (2013) to 35,398 (2024); 8,180 reach the age limit of 70 between 2025 and 2028; average 1,383 patients per GP on 1 January 2025 (SISAC) — [FIMMG/GIMBE, March 2026](https://www.fimmg.org/it/20260317_CS_GIMBE_Carenza_Medici_di_Famiglia-pdf/); [LaPresse](https://www.lapresse.it/salute/sanita/2026/03/17/emorragia-di-medici-di-famiglia-in-18-regioni-ne-mancano-piu-di-5-700/) (S)
- Three quarters of GPs in service graduated more than 27 years ago (PON Gov Cronicita questionnaire); in an older FIMMG-Politecnico survey 73% of GPs in the South and Islands used software they had bought personally — [Quotidiano Sanita](https://www.quotidianosanita.it/studi-e-analisi/pon-gov-cronicit-fino-al-settembre-il-questionario-sulla-digital-health-rivolto-ai-medici-di-medicina-generale/); [Quotidiano Sanita](http://www.quotidianosanita.it/lavoro-e-professioni/articolo.php?articolo_id=50513) (S)
- 2026 survey (Osservatorio Sanita Digitale with FIMMG): 61% of GPs already use generative AI, mostly general-purpose online platforms — [Medico e Paziente](https://medicoepaziente.it/2026/ia-e-mmg-la-formazione-non-tiene-il-passo-dellinnovazione/) (S)

### Inferences
- **Machine classes, ordered by my estimate of prevalence in Italian GP practices (shares are my own rough estimates, anchored on the figures above; no census exists):**

| # | Class | Typical hardware | Rough share | Why I place it there |
|---|---|---|---|---|
| 1 | Mainstream Windows 11 office PC, 2019-2024 | Intel Core 8th-13th gen (U/P laptops, i3/i5 desktops and mini PCs) or Ryzen 3000-7000U; 8 or 16 GB DDR4 (DDR5 from 2022); SATA or NVMe SSD; Intel UHD/Iris Xe or AMD Vega/660M/680M iGPU; no NPU | 45-55% | Windows 11 is about 73% of Italian Windows use; most of it predates the AI-PC wave |
| 2 | Legacy Windows 10 PC, 2015-2019 | Intel 4th-7th gen (not Windows 11 eligible) or unmigrated 8th gen; 4-8 GB DDR3/DDR4, often one module; SATA SSD or HDD; Intel HD/UHD 6xx | 20-30% | Windows 10 still about 26% in Italy (Oct 2026); 55% of EU Windows 10 devices not expected to migrate; updates run to Oct 2027 |
| 3 | "AI PC" without Copilot+ rating, 2024-2026 | Core Ultra 100/200U/H, Ryzen 8040/200; 16 GB DDR5/LPDDR5; NVMe; Arc or Radeon 780M iGPU; 10-16 TOPS NPU | 10-15% | AI-capable was 40-44% of European sales in 2025, but that is one year of sales and mostly this tier |
| 4 | Copilot+ PC, 2024-2026 | Core Ultra 200V (Lunar Lake), Core Ultra 300 (Panther Lake), Ryzen AI 300/400, Snapdragon X; 16-32 GB soldered LPDDR5x; 40+ TOPS NPU | 3-8% | Copilot+ was 5-15% of AI-capable notebook sales and carried a 57% price premium |
| 5 | PC with a discrete GPU | Gaming laptop (RTX 3050/4050/4060, 4-8 GB) or a desktop with GTX 1650/RTX 3060-class card | about 5%, at most 10% | JPR puts discrete penetration near 12% for all PCs including gamers; office buyers are below that |
| 6 | Windows on Arm (subset of class 4) | Snapdragon X / X2 | 1-2% | 1.2-3.2% of notebook sales, only since mid-2024 |
| 7 | Apple Silicon Mac | M1-M5, 8-32 GB | near zero where Millewin is used; relevant only for browser-based software | Millewin is Windows-only |

- The practical floor for an installer is "Windows 10/11, 4 cores with AVX2, 8 GB RAM, SATA SSD". Every Windows 11-eligible x86 PC (Intel 8th gen / Ryzen 2000 and later, my background knowledge, not re-verified here) has AVX2; Windows 10-only machines back to Intel 4th gen also have it, but older Pentium/Celeron/Atom parts may not.
- 8 GB will stay common at both ends of the fleet: old machines bought to the 4-8 GB minimum, and 2026-2027 machines downgraded because of DRAM prices. The 26B model (17 GB) is therefore out of reach for the majority of the fleet; even 16 GB is not enough to hold it fully in RAM next to Windows and the practice software. Only 32 GB machines (rare in offices, and getting rarer in new sales) run it comfortably.
- Desktops and mini PCs in practices are more likely than laptops to have two memory modules and free slots, so "add a second 8/16 GB module" is a realistic, cheap remedy the installer can recommend - although the 2026 price of that module has roughly doubled.

### Gaps
- No survey of the actual hardware in Italian GP practices (age, CPU, RAM, storage) was found; FIMMG/Politecnico surveys cover software use and attitudes, not hardware.
- No public hardware requirements found for FPF, Atlas Medica, Profim/Iatros; Doctolib (browser-based) was not checked.
- No measured data on: share of laptops with a single memory module, share of PCs still booting from a hard disk, discrete-GPU share in commercial PCs, average age or replacement cycle of PCs in Italian small firms.
- Could not open StatCounter directly: the November 2026 Italian figure is missing and the October figure is second-hand.

## 2. CPU-only speed

### Takeaway
Generation speed on a CPU is set by memory bandwidth: published llama.cpp-class results sit at 50-65% of "theoretical bandwidth divided by bytes read per token", which gives about 5-8 tokens/s for the E4B and 4-7 for the 26B on dual-channel DDR4 and roughly double on DDR5; a single memory module halves it. Prompt processing is set by CPU compute and is the real problem on old machines: 15-75 tokens/s means a 3,000-token clinical prompt takes one to three minutes before the first word.

### Cited Findings

**Measured, our two models or their closest relatives**
- Gemma 4 26B-A4B, Q4, CPU only: about 7 tokens/s on a used Intel i5-8500 desktop (6 cores, 32 GB, no GPU), KoboldCpp on Linux, spring 2026; the dense 12B on the same machine "low single digits" — [TerminalBytes](https://terminalbytes.com/run-gemma-4-mini-pc-without-gpu/); [secondary report](https://aiproductivity.ai/news/gemma-4-26b-cpu-no-gpu-7-tokens-per-second/) (S)
- Gemma 4 26B-A4B, Q8_0, 13-year-old Xeon, no GPU: 5.2 tokens/s generation, about 16 tokens/s prompt evaluation (2026) — [runaihome.com](https://runaihome.com/blog/gemma-4-26b-cpu-only-xeon-home-lab-inference-2026/); [kunalganglani.com](https://www.kunalganglani.com/blog/gemma-4-cpu-inference-benchmark) (S)
- Gemma 4 26B-A4B on a 64-core/128-thread AMD CPU: 8.80 tokens/s (memory configuration not stated) — [DEV Community](https://dev.to/amit_raz_4280cb3a49bb4086/i-ran-googles-new-gemma-4-models-locally-26b-and-31b-heres-what-i-found-4o2g) (S)
- Gemma 4 E4B on Intel Lunar Lake (Windows, LiteRT-LM, Google's own table, 2026): CPU 173 tokens/s prefill and 17 tokens/s decode; same table: Apple M4 Max CPU 27 tokens/s, Samsung S26 Ultra CPU 18 tokens/s, Raspberry Pi 5 CPU about 51 prefill / 3.2 decode — [Google AI Edge](https://ai.google.dev/edge/litert-lm/models/gemma-4) (S)
- Gemma 4 E2B and E4B on an Intel i5-1135G7 laptop with 16 GB, Ollama: "about 8 to 16 tokens/s" (one reviewer; the range covers both models) — [gptnest.com](https://www.gptnest.com/guide-to-deploying-the-gemma-4-model-locally/) (S)
- Gemma 4 12B QAT Q4_0 (7.6 GB) on a Ryzen 7 7840HS, DDR5-4800, 8 threads, August 2026: 14 tokens/s prefill, 5.3 tokens/s decode — [llama.cpp discussion 27519](https://github.com/ggml-org/llama.cpp/discussions/27519) (D)

**Measured proxies (state as proxies)**
- Gemma 3 4B via Ollama on a Ryzen AI 5 PRO 340 laptop, CPU only: 17.37 tokens/s generation, 38.76 prefill — [note.com](https://note.com/asagi_ai_lab/n/n9df86dad074b?hl=en) (S)
- gemma3:4b 13.1-13.8 and qwen3:4b 12.7-13.4 tokens/s on a 4-vCPU virtual machine without GPU — [homelabproof.com](https://homelabproof.com/guides/ollama-cpu-only/) (S)
- "3-4B models run at about 7-10 tokens/s on an Intel i5 laptop" (CPU model not named) — [localaimaster.com](https://localaimaster.com/blog/run-llm-cpu-only) (S)
- Llama 2 7B Q4_0 on an Intel i7-8550U (4 cores, 2017 laptop): pp512 13.4 and tg128 5.6 tokens/s with 4 threads; 16.3 and 6.4 with 8 threads; a 2011 Dell Latitude E6420: about 2 and 1.9-2.5 — [Marcus Groeber](https://www.mgroeber.de/benchmarking-llamacpp-on-legacy-hardware-2.html) (S)
- Llama 2 7B Q4_0 on an Intel i7-1185G7 (Tiger Lake), CPU only, June 2025: pp512 73.3, tg128 5.24 — [llama.cpp Vulkan thread](https://github.com/ggml-org/llama.cpp/discussions/10879) (D)
- Mistral 7B Q4_K_M on a Ryzen 8000-class mini PC, CPU only, June 2026: tg128 12.97 tokens/s — [llama.cpp discussion 24222](https://github.com/ggml-org/llama.cpp/discussions/24222) (D)
- Llama 3.2 3B via Ollama, CPU only: Framework 13 with Ryzen AI 5 340 23.8 tokens/s; Intel N150 mini PC with 16 GB 9.06; Core 2 Quad Q8400 1.09; gpt-oss 20B (MoE) on a low-power x86 board 8.52 — [geerlingguy/ai-benchmarks](https://github.com/geerlingguy/ai-benchmarks) (D)
- Qwen3-30B-A3B int4 under OpenVINO on a Core Ultra X7 358H (Panther Lake, 64 GB LPDDR5X-8533), CPU only, August 2026: 21.1 tokens/s — [NoLlama issue 32](https://github.com/aweussom/NoLlama/issues/32) (D)
- Llama 2 7B Q4_0 on Snapdragon X Elite, CPU, 12 threads, 2024: pp512 63-67, tg128 about 20; the Arm-specific Q4_0_4_8 format: pp512 169-179, tg128 about 23 — [llama.cpp discussion 8273](https://github.com/ggml-org/llama.cpp/discussions/8273) (D)
- Llama 3.1 8B Q4_K_M on an i7-12700 (8 P-cores, AVX2), 8 threads: about 8-11 tokens/s — [bigiron.cc](https://www.bigiron.cc/guides/llama-cpp-tuning-for-cpu-only-homelab-inference) (S)

**What limits it**
- Theoretical bandwidth: dual-channel DDR4-3200 51.2 GB/s, dual-channel DDR5-5600 89.6 GB/s; a single module halves it — [PromptQuorum](https://www.promptquorum.com/local-llms/best-cpu-only-llm); [gpuwerk MoE guide](https://gpuwerk.com/blog/moe-cpu-offload-llama-cpp/) (S)
- A laptop with 32 GB LPDDR5-6400: about 102 GB/s theoretical but only about 40 GB/s measured with STREAM on the CPU at 15 W — [llama.cpp discussion 24222](https://github.com/ggml-org/llama.cpp/discussions/24222) (D)
- Single versus dual channel, anecdotes only: 1.5 to 4 tokens/s on a 34B model after replacing one 64 GB module with two 32 GB modules; about 9 to about 22 tokens/s on an 8B model after fixing a single-channel laptop (the upgrade also added capacity) — [acta.ai citing llama.cpp discussion 3167](https://acta.ai/blogs/run-llm-on-cpu-without-gpu) (S)
- Power mode: Framework 13 (Ryzen AI 300), Qwen3-8B: 9.87 tokens/s in power-saver versus 13.41 in performance mode (+34-36%); "on battery you are measuring your power governor" — [msf.github.io](https://msf.github.io/blogpost/local-llm-performance-framework13.html) (S)
- Power limit, same class of machine: a handheld with Ryzen 8840U pinned to 5 W gave about 17 GB/s memory throughput and 3.5 tokens/s; at 20 W about 80 GB/s and 15-16 tokens/s (9B model, Sept 2026). A Ryzen 7840U raised from 15 W to 28-30 W gained about 30%, but after about 8 minutes of sustained load it throttled to below the stock speed — [llama.cpp discussion 24222](https://github.com/ggml-org/llama.cpp/discussions/24222) (D)
- Hybrid P/E-core CPUs: llama.cpp's own default uses one thread per performance core (8 threads on an i9-13900HX with 8P+16E); wrappers with a fixed default of 4 threads were slower; guidance is P-cores only, no hyper-thread siblings — [yzma pull request 372](https://github.com/hybridgroup/yzma/pull/372) (S)
- A page-reading benchmark found the hand-tuned AVX2 CPU path twice as fast in generation as OpenVINO's CPU plugin on an i5-9500T — [jsapede/llama-intel-igpu-bench](https://github.com/jsapede/llama-intel-igpu-bench) (D)

### Inferences
- **How well does "bandwidth / bytes per token" predict?** Efficiency = measured tokens/s x bytes per token / theoretical bandwidth. Published CPU results: i5-8500 with the 26B about 0.62 (assuming dual DDR4-2666), 7840HS with the 12B 0.52, Ryzen 8000 mini PC with Mistral 7B about 0.63 (assuming DDR5-5600), Snapdragon X Elite 0.59, Lunar Lake with E4B (LiteRT) about 0.41. So: **tokens/s = 0.5-0.65 x bandwidth / bytes per token** for llama.cpp-class engines. It predicts within about +/-30% when the memory configuration is known; it fails when the CPU is power-limited (5-15 W laptops) or very old (compute-bound).
- **Our own numbers sit below that line.** The 5800X3D results (6.4 and 4.5 tokens/s) correspond to efficiency 0.41 and 0.33 if the RAM is DDR4-3200 dual-channel (the brief does not give the speed). A six-year-older i5-8500 is reported at 7 tokens/s on the 26B. Either the published figure is optimistic (short context, single run, second-hand) or our engine leaves 30-50% on the table on CPU. Worth one controlled run of stock llama.cpp on the same machine before designing around the lower figure.
- **Expected generation speed, CPU only (estimates; low end = our engine's calibration, high end = llama.cpp-class 0.6):**

| Memory configuration | Theoretical GB/s | E4B tokens/s | 26B tokens/s (needs 32 GB) |
|---|---|---|---|
| DDR4-2400/2666, one module | 19-21 | 2.5-4 | 1.7-3.3 |
| DDR4-2666, two modules | 43 | 5-8 | 3.7-6.7 |
| DDR4-3200, two modules | 51 | 6.4-9 | 4.5-8 |
| DDR5-4800, two modules | 77 | 9.5-14 | 6.7-12 |
| DDR5-5600, two modules | 90 | 11-16 | 8-14 |
| LPDDR5x-7500/8533, soldered | 120-137 | 15-25 (17 measured on Lunar Lake) | 10-21 (21 measured for a 30B-A3B on Panther Lake) |

- **Expected prompt-processing speed, CPU only (compute-bound, estimates from the proxies above):** 2017-2019 four-core laptop 13-20 tokens/s; 2020-2021 four-core laptop about 40-75; six-to-eight-core desktop 2018-2022 roughly 30-80; 2024-2026 laptop 40-175. A 3,000-token prompt therefore costs about 150-230 s, 40-75 s, 40-100 s and 17-75 s respectively. On old machines time-to-first-token, not generation, is the binding constraint; prompt caching and short prompts matter more than any engine choice.
- AVX2 is the working baseline. AVX-512/VNNI helps prompt processing where present (Zen 4/5, Tiger Lake, Ice Lake) but cannot raise generation speed past the bandwidth limit; no clean measurement was found, so I would not design around it.
- Installer pitfalls for CPU-only machines: (1) one memory module or mismatched modules; (2) Windows power mode "best power efficiency", battery operation, vendor "quiet" profiles; (3) wrong thread count on hybrid CPUs (use physical P-cores); (4) thermal throttling after 5-10 minutes on thin laptops and fanless mini PCs - benchmark for several minutes, not for 128 tokens; (5) 8 GB machines where the 5.1 GB E4B competes with Windows and the practice software; (6) no AVX2 on very old or low-end chips.

### Gaps
- No published measurement of Gemma 4 E4B or 26B-A4B on most of the named office CPUs (i5-8250U, i5-10400, i5-1235U, i5-1335U, i5-12400, i5-13400, Ryzen 5 3600, 5600G, 5500U, 5625U, 7530U); the table is extrapolation.
- No controlled single-versus-dual-channel benchmark, no measured AVX-512 versus AVX2 comparison, no measured P-core versus P+E-core comparison on a 4B model.
- CPU prompt-processing speed for the E4B itself was found only for Lunar Lake (173 tokens/s); our own measurements do not include it.

## 3. Integrated GPUs

### Takeaway
An integrated GPU shares the same memory, so it barely changes generation speed (0.9-1.5 times the CPU) but multiplies prompt processing by 3 to 10. The effect depends sharply on generation: Intel UHD/Iris Xe and Meteor Lake Arc bring little or nothing through Vulkan, AMD Radeon 680M/780M/880M/890M bring about 20 tokens/s on 4B-7B models, and Lunar Lake / Panther Lake Arc reach 25 tokens/s with 900-1,400 tokens/s of prompt processing. The software path changes results by 2-5 times on the same chip, and Windows by default lets an integrated GPU use only half of system RAM.

### Cited Findings

**Our models, measured**
- Gemma 4 E4B (UD-Q4_K_XL, 5.13 GB) on Radeon 780M, Ryzen 7 PRO 7840U, 32 GB LPDDR5-6400, Vulkan via LM Studio, 15 W, August 2026: pp 283.7, tg 19.2 tokens/s — [llama.cpp discussion 24222](https://github.com/ggml-org/llama.cpp/discussions/24222) (D)
- Gemma 4 E4B on Intel Lunar Lake integrated Arc (Windows, LiteRT-LM, Google, 2026): GPU 1,202 tokens/s prefill and 25 decode, versus CPU 173 and 17; peak memory about 7.1 GB (GPU) and 9.4 GB (CPU) — [Google AI Edge](https://ai.google.dev/edge/litert-lm/models/gemma-4) (S)
- Gemma 4 26B-A4B Q4_K_M (about 16 GB) on Radeon 780M, Ubuntu, llama.cpp Vulkan, all layers on the iGPU, June 2026: llama-bench pp128 208.7, tg64 25.0; in chat about 117.6 and 24.4. Ollama's own build of the same model on the same machine: about 4.5 tokens/s — [llama.cpp discussion 24222](https://github.com/ggml-org/llama.cpp/discussions/24222) (D)
- Same thread, Ryzen 7 PRO 7840U, 15 W, with a draft head for speculative decoding: 26B QAT Q4_0 pp 194.6 / tg 20.6; QAT UD-Q4_K_XL 200.2 / 22.3; at 28-30 W 300.5 / 29.7; after about 8 minutes of load pp 120-160 / tg 11-17 — [llama.cpp discussion 24222](https://github.com/ggml-org/llama.cpp/discussions/24222) (D)
- Gemma 4 26B-A4B Q4_K_M on Radeon 760M (Ryzen 5 7640HS mini PC, 96 GB DDR5), Vulkan: about 239 pp, about 21 tg — [starryhope.com](https://www.starryhope.com/minipcs/gemma-4-on-mini-pcs/); [DEV Community](https://dev.to/hrodrig/21-toks-gemma-4-on-a-ryzen-mini-pc-llamacpp-vulkan-and-the-messy-truth-about-local-chat-m82) (S)
- Gemma 4 26B-A4B Q5_K_M on Intel Arc 140T (Core Ultra 255H, Arrow Lake), SYCL, Linux, 31 May 2026: pp512 223.8, tg128 12.7 — [llama.cpp SYCL thread](https://github.com/ggml-org/llama.cpp/discussions/23313) (D)

**Proxy: Llama 2 7B Q4_0 (3.83 GB), llama.cpp Vulkan scoreboard, all layers on the iGPU (rows are labelled by CPU family; scoreboard as of December 2026)** — [llama.cpp Vulkan thread](https://github.com/ggml-org/llama.cpp/discussions/10879) (D)

| CPU family (iGPU) | pp512 | tg128 |
|---|---|---|
| Intel Core 11th gen (Iris Xe) | 187 | 10.4 |
| Intel Core 12th gen | 195 | 9.9 |
| Intel Core Ultra 100 (Meteor Lake Arc) | 186 (78 with flash attention on) | 8.2 |
| Intel Core Ultra 200 (Lunar / Arrow Lake Arc) | 865 | 24.4-25.1 |
| Intel Core Ultra 300 (Panther Lake) | 1,380 | 24.5 |
| AMD Ryzen 6000 (Radeon 680M) | 241-278 | 21.2 |
| AMD Ryzen 7000 (780M class) | 282-313 | 19.9-20.1 |
| AMD Ryzen 8000 | 267-311 | 19.8-21.3 |
| AMD Ryzen AI 300 (880M/890M) | 479-533 | 22.4-23.9 |
| AMD Ryzen AI 400 | 131-150 | 17.7-19.0 |
| AMD Ryzen AI Max+ 300 (8060S) | 1,487-1,704 | 51.8-54.4 |

- Same machine, iGPU versus CPU: Intel i7-1185G7 Iris Xe, June 2025: iGPU 106.2 pp / 5.89 tg versus CPU 73.3 / 5.24 — [llama.cpp Vulkan thread](https://github.com/ggml-org/llama.cpp/discussions/10879) (D)
- Same machine: Intel UHD 630 (i5-9500T, Linux, Qwen3-0.6B Q8_0, OpenVINO 2026.5): CPU AVX2 93.3 pp / 25.3 tg; OpenVINO on the iGPU 169.7 / 12.5; Vulkan on the iGPU 79.3 / 8.9. The author: Vulkan "brings nothing on this hardware"; OpenVINO GPU is worth it only for prompt-heavy work — [jsapede/llama-intel-igpu-bench](https://github.com/jsapede/llama-intel-igpu-bench) (D)
- Same machine: Radeon 780M, Ryzen 7 7840HS, DDR5-4800, Gemma 4 12B Q4_0, August 2026: ROCm 54 pp / 4.5 tg; Vulkan 39 / 4.7; CPU 14 / 5.3 — [llama.cpp discussion 27519](https://github.com/ggml-org/llama.cpp/discussions/27519) (D)
- Same machine: Ryzen 8000-class mini PC, Mistral 7B Q4_K_M: iGPU 18.18 versus CPU 12.97 tokens/s — [llama.cpp discussion 24222](https://github.com/ggml-org/llama.cpp/discussions/24222) (D)
- Lunar Lake Core Ultra 7 258V, SYCL, Ubuntu, 12 June 2026, Llama 2 7B Q4_0: pp512 535.6, tg128 24.6 (flash attention on: 246 / 25.3) — [llama.cpp SYCL thread](https://github.com/ggml-org/llama.cpp/discussions/23313) (D)
- Panther Lake Xe3 (12 EU), SYCL, 2 June 2026, Llama 2 7B Q4_0: 652 / 19.2; on the same machine Vulkan had higher prompt speed (770 versus 305) and SYCL higher generation (17.6 versus 14.6) for a 7B model — [llama.cpp SYCL thread](https://github.com/ggml-org/llama.cpp/discussions/23313) (D)
- Panther Lake Arc B390 (Core Ultra X7 358H, 64 GB LPDDR5X-8533), OpenVINO, Qwen3-30B-A3B int4, August 2026: GPU 52.7 tokens/s versus CPU 21.1; a Lunar Lake 140V gave "about half, with disk offload" — [NoLlama issue 32](https://github.com/aweussom/NoLlama/issues/32) (D)
- Arc B390, Qwen3.6-35B-A3B: SYCL 25-27 tokens/s versus Vulkan 13.1; the same SYCL benchmark fell to 8.8 after about 31 hours of uptime and several model loads — [local-ai-registry pull request 207](https://github.com/sybil-solutions/local-ai-registry/pull/207) (S)
- Radeon 780M, MoE prompt processing: gpt-oss 20B ROCm 533 pp / 26.0 tg, Vulkan 403 / 29.4; at 32k tokens of context Vulkan prompt speed fell to 62 (Aug 2026) — [llama.cpp discussion 27519](https://github.com/ggml-org/llama.cpp/discussions/27519) (D)
- Radeon 780M, Qwen3.5 4B: 24.8 tokens/s at Q4_K_M, 17.1 at Q8_0 (community-submitted) — [llamaperf.com](https://llamaperf.com/gpu/radeon-780m) (S)
- Older AMD: Ryzen 7 5800U (Vega 8), 64 GB DDR4, qwen3:30b-a3b Q4_K_M via Ollama: about 12 tokens/s (April 2026) — [ideasfixer blog](https://ideasfixer.blogspot.com/2026/04/running-llms-locally-amd-apu-vs.html) (S)

**How much memory Windows gives an integrated GPU**
- Intel's Windows 11 support page: shared graphics memory is "limited by OS to one-half of System Memory" — [buysellram.com quoting Intel](https://www.buysellram.com/blog/128gb-ai-pc-gpu-memory/) (S)
- Intel "Shared GPU Memory Override" (Arc driver 32.0.101.6987, 2025; integrated Arc on Core Ultra series 1 and 2 only): default 57%, user-settable up to 87% — [Tom's Hardware](https://www.tomshardware.com/pc-components/gpu-drivers/intels-new-graphics-driver-lets-you-dedicate-up-to-87-percent-of-laptop-memory-capacity-to-the-igpu-for-vram-core-ultra-cpus-get-shared-gpu-memory-override-feature) (S)
- AMD Variable Graphics Memory moves RAM to the GPU through Adrenalin with a restart; that memory is then no longer available as system RAM. One user reports Windows letting a Radeon 890M use only about 3.5 GB of a 96 GB machine — [DEV Community](https://dev.to/lanternproton/windows-vs-linux-for-local-ai-my-radeon-890m-has-96gb-of-ram-but-windows-only-lets-me-use-35gb-39ln) (S)
- On Linux the 780M exposed 33 GB to Vulkan on one machine; with a 16 GB BIOS setting Vulkan saw 24 GB and ROCm 12-16 GB — [llama.cpp discussion 24222](https://github.com/ggml-org/llama.cpp/discussions/24222) (D)

### Inferences
- **Conversion rule from the public Llama 2 7B table to the E4B** (three machines where both were measured, see section 4): E4B generation is about 0.8-1.0 times, and prompt processing about 1.0-1.4 times, the Llama 2 7B Q4_0 figure. The 780M confirms it (E4B 19.2 versus 20 for the proxy; 284 versus 282-313).
- **Expected E4B speed on integrated GPUs (estimates unless marked measured):**

| iGPU | Prompt tokens/s | Generation tokens/s | Versus the same machine's CPU |
|---|---|---|---|
| Intel UHD 620/630/730/770 | 30-170 (OpenVINO best) | 3-6 | generation slower than CPU; prompt up to 1.8x with OpenVINO only |
| Intel Iris Xe (11th-13th gen) | 100-250 | 6-10 | generation about equal; prompt 1.5-3x |
| Intel Arc, Meteor Lake | 80-250 | 7-8 through Vulkan | not worth it through Vulkan; untested with OpenVINO/SYCL |
| Intel Arc 130V/140V, Lunar Lake | 1,202 measured (LiteRT); 540-870 llama.cpp | 25 measured | generation 1.5x, prompt 7x |
| Intel Arc B390, Panther Lake | 650-1,400 | 19-25 | similar to Lunar Lake |
| AMD Vega 6/7/8 (Ryzen 3000-5000) | no data | no data | unknown |
| AMD Radeon 660M/680M | 240-280 | 17-21 | generation 1.0-1.4x, prompt 3-5x |
| AMD Radeon 760M/780M | 284 measured | 19.2 measured | generation 1.0-1.4x, prompt 3-5x |
| AMD Radeon 880M/890M | 480-530 | 20-24 | as above |

- **26B on an integrated GPU**: measured 21-25 tokens/s and 200-240 tokens/s of prompt processing on Radeon 760M/780M mini PCs with 32-96 GB of DDR5 under Linux; 12.7 on Arrow Lake Arc at Q5. These exceed what our 3.8 GB-per-token estimate allows on DDR5-5600 (25 x 3.8 = 95 GB/s, above the 90 GB/s theoretical), so either llama.cpp reads less per token than we assume or the short benchmark flatters the result; verify before relying on it.
- **Windows memory cap decides which model can use the iGPU**: with the default half-of-RAM rule the E4B (5.1 GB) fits on any 16 GB machine and just about on an 8 GB one (4 GB cap: it does not fit), while the 26B (17 GB) does not fit on the iGPU even with 32 GB of RAM (16 GB cap). Running the 26B on an iGPU under Windows therefore needs partial placement or a 64 GB machine, or the Intel override.
- **The limiting quantity** is the same system-memory bandwidth as for the CPU in generation (hence the small gain), and GPU compute in prompt processing (hence the large gain). For a prompt-heavy clinical workload (long record, short answer) the iGPU is worth using on AMD 600M-series and later and on Intel Lunar Lake and later, even where generation does not improve.
- Installer pitfalls: (1) the back end matters more than the chip - Ollama 4.5 versus llama.cpp Vulkan 25 tokens/s on the same 780M; SYCL 25-27 versus Vulkan 13 on the B390; OpenVINO versus Vulkan on UHD 630; (2) flash attention halves or worse the prompt speed on several Intel iGPUs (Meteor Lake 186 to 78, Lunar Lake SYCL 536 to 246); (3) on Intel pre-Arc graphics the "GPU" path is slower than the CPU - detect and fall back; (4) the shared-memory cap and BIOS "UMA" setting; (5) power limit and throttling (15 W versus 28 W is 30%; throttling after 8 minutes undoes it); (6) driver age - results degrade with uptime on at least one Intel driver; (7) the single-module penalty applies to the iGPU as well.

### Gaps
- No measurement of the E4B on Intel UHD 620/630/730/770, Iris Xe, Meteor Lake Arc, AMD Vega or Radeon 660M/680M; the table rows are converted from the Llama 2 7B proxy or from a 0.6B model.
- Almost all integrated-GPU numbers were taken on Linux; Windows Vulkan, DirectML and OpenVINO-on-Windows figures for these chips were not found (the Lunar Lake LiteRT row is the exception).
- No DirectML numbers at all.

## 4. Small and mid discrete GPUs

### Takeaway
Any card with 6 GB or more runs the E4B entirely on the GPU at 40-95 tokens/s with 1,000-3,500 tokens/s of prompt processing, ten times a CPU. For the 26B the useful configuration on 4-12 GB cards is "dense part on the GPU, experts in system RAM": published results are 17-33 tokens/s on 4-8 GB laptop cards and 25-50 on 8 GB desktop cards, and the limit becomes system-RAM bandwidth divided by the 0.9 GB of experts read per token - so the CPU's memory, not the card, sets the speed.

### Cited Findings

**Gemma 4 E4B fully on a discrete GPU, measured**
- RTX 3060 Ti 8 GB (Ryzen 7 3800X, Ubuntu, CUDA, Q4_K_M, 11 May 2026): pp512 3,538, tg128 94.8; at 16k tokens of context 2,461 and 84.2 — [gist](https://gist.github.com/selfup/8954c1850d9103dce94e8d191f57a119) (D)
- Intel Arc B580 12 GB (Core Ultra 5 250K, SYCL, Q4_0, 14 June 2026): pp512 2,763, tg128 82.3 (Llama 2 7B on the same machine and day: 1,954 and 83.7) — [llama.cpp SYCL thread](https://github.com/ggml-org/llama.cpp/discussions/23313) (D)

**Proxy: Llama 2 7B Q4_0, all layers on the GPU (CUDA unless noted)** — [llama.cpp CUDA thread](https://github.com/ggml-org/llama.cpp/discussions/15013) (D); Vulkan rows from the [Vulkan thread](https://github.com/ggml-org/llama.cpp/discussions/10879) (D); SYCL rows from the [SYCL thread](https://github.com/ggml-org/llama.cpp/discussions/23313) (D)

| GPU | VRAM | pp512 | tg128 | Note |
|---|---|---|---|---|
| Quadro P1000 (GTX 1050 class) | 4 GB | 183 | 14.0 | |
| GTX 1050 Ti (Vulkan) | 4 GB | 136 | 21.0 | |
| Quadro T1000 (GTX 1650 class) | 4 GB | 79 | 27.8 | prompt figure looks anomalous |
| Quadro P2000 | 5 GB | 309 | 23.6 | |
| GTX 1060 | 6 GB | 417-446 | 27.8-28.2 | |
| GTX 1660 | 6 GB | 149-154 | 41.4 | |
| GTX 1660 Ti Mobile (Vulkan) | 6 GB | 512 | 56.6-57.3 | |
| RTX A1000 laptop (RTX 3050-laptop class), 40 W | 6 GB | 1,116-1,245 | 37.4-39.0 | 13 Nov 2026 |
| RTX 4050 laptop | 6 GB | 1,726 | 43.7 | |
| RTX 2060 SUPER | 8 GB | 1,420-1,564 | 60.0-61.1 | |
| RTX 3060 | 12 GB | 2,138-2,408 | 75.6-76.9 | |
| RTX 3060 Ti | 8 GB | 2,675-2,991 | 92.2-96.5 | 19 Sept 2026 |
| RTX 4060 laptop (Vulkan) | 8 GB | 2,136-2,358 | 59.5-60.0 | |
| RTX 4060 Ti | 8 GB | 3,395-3,803 | 63.9-64.0 | |
| RTX 5060 Ti | 16 GB | 3,737-4,196 | 90.9-93.5 | |
| Radeon RX 6600 (Vulkan) | 8 GB | 759-805 | 50.6-53.2 | |
| Radeon RX 7600 (Vulkan) | 8 GB | 1,167-1,353 | 58.0-60.9 | |
| Arc A380 (SYCL) | 6 GB | 495 | 23.8-25.6 | OpenVINO on the same card: 1,497-1,514 pp / 18-19 tg |
| Arc A750 (Vulkan) | 8 GB | 1,076 (303 with flash attention) | 42.7-44.0 | |
| Arc A770 (SYCL) | 16 GB | 894-1,877 | 55.5-73.7 | |
| Arc B570 (SYCL) | 10 GB | 1,356 | 72.5-76.7 | |
| Arc B580 (SYCL; Vulkan 621 / 70-72) | 12 GB | 1,954-2,582 | 77-88 | |

- 4 GB cards cannot hold a 4B Q4 model plus its context: Qwen3.5 4B Q4_K_M on a GTX 1050 Ti laptop via Ollama: 11.4-14.6 tokens/s because part of the model runs on the CPU — [mischianti.org](https://mischianti.org/ollama-benchmark-gtx-1050-ti-tesla-p100-dgx-spark-tool-calling/); [llm-bench.io](https://llm-bench.io/models/qwen3-5-4b) (S)
- Other measured small cards, Llama 3.2 3B via Ollama: RX 6500 XT 39.8 tokens/s, RX 7600 48.5, Arc A310 13.4, Arc B580 47.4, RTX 3060 112.8-122.9, Nvidia A400 35.5 — [geerlingguy/ai-benchmarks](https://github.com/geerlingguy/ai-benchmarks) (D)

**Gemma 4 26B-A4B, partly on a small GPU**
- RTX 3060 Ti 8 GB, llama.cpp build b13024 with `--cpu-moe` (all experts in system RAM), Q4_K_M, 16k context, median of three runs: 47.4 tokens/s; tuned Ollama 45.3. System RAM not stated — [agihunt.info](https://agihunt.info/en/p/1a274f1e6cde9d07105e1f3d225); [llamaperf.com](https://llamaperf.com/model/gemma-4) (S)
- GTX 1080 8 GB with `--n-cpu-moe 20`: 49.6 tokens/s — [llamaperf.com](https://llamaperf.com/model/gemma-4) (S)
- RTX 4060 8 GB with 16 GB of system RAM, QAT UD-Q4_K_XL, vision enabled, July 2026: about 25 tokens/s — [vramcalculator.com](https://vramcalculator.com/run-26b-on-rtx-4060/) (S)
- RTX 3060 12 GB, a 2-bit quantisation (IQ2_M, 9.97 GB) fully on the GPU with a non-mainline fork and 32k context: "about 40-55 tokens/s", method not stated; a desktop session takes VRAM the context needs — [GitHub](https://github.com/julien9679/Gemma-4-26B-A4B-on-RTX-3060-12GB) (D)
- Estimates only (not measurements): 15-22 tokens/s with 18 of 30 layers on an 8 GB card; about 9 tokens/s on an RTX 4060 — [botmonster.com](https://botmonster.com/ai/gemma-4-26b-moe-8gb-vram-budget-hardware-setup-guide/); [modelfit.io](https://modelfit.io/can-i-run/gemma4-26b-a4b-q4-on-rtx-4060/) (S)

**Proxy MoE models on 4-8 GB cards (Qwen3.6-35B-A3B)**
- GTX 1060 6 GB: about 3 tokens/s with default layer offload, 10-17 with experts moved to RAM — [jpmrblood](https://jpmrblood.codeberg.page/2026/06/02-llama-cpp-35b-model-6gb-vram-guide/) (S)
- 6 GB laptop card: 5.2 tokens/s with no experts in RAM, 21.5 with `-ncmoe 40`, VRAM peak falling from 5.9 to 2.9 GB — [kunbuilds.com](https://kunbuilds.com/en/posts/llama-cpp-moe-offload) (S)
- 8 GB laptop card: 4.02 to 32.82 tokens/s with `--n-cpu-moe 28` — [XDA Developers](https://www.xda-developers.com/i-stopped-thinking-my-8gb-gpu-was-too-small-after-learning-to-offload-moe-llm-layers-to-ram/) (S)
- GTX 1650 Max-Q 4 GB with dual-channel DDR4-2933 (46.9 GB/s): about 21.7 tokens/s; the MoE rows ran at 38-59% of the system-memory ceiling, a dense model at 87-91%; "a bigger card would not help much" — [DEV Community](https://dev.to/jaxsinclair/the-4gb-card-isnt-the-bottleneck-84-of-a-ddr4-channel-is-3l9h) (S)
- gpt-oss 20B entirely on an RTX 3060 12 GB: 79-84 tokens/s — [geerlingguy/ai-benchmarks](https://github.com/geerlingguy/ai-benchmarks) (D)

**What limits the hybrid configuration**
- Rule of thumb from 2026 llama.cpp MoE guides: generation speed is about system-RAM bandwidth divided by the expert bytes read from RAM per token, at about half efficiency; worked example for a model reading 1.4 GB per token: about 36 tokens/s on dual DDR4-3200, about 64 on dual DDR5-5600 (the search summary did not say which of the two guides carries which sentence) — [quantized.uk](https://quantized.uk/cookbook/moe-expert-offload-llamacpp/); [gpuwerk.com](https://gpuwerk.com/blog/moe-cpu-offload-llama-cpp/) (S)
- If routed experts were instead copied to the GPU for every token, PCIe 4.0 would cap generation near 24 tokens/s (an arithmetic estimate, not a measurement); hence experts are computed on the CPU or kept in a GPU-side cache — [cloudmash.blog](https://cloudmash.blog/posts/moe-expert-offload-lru-cache-consumer-gpu/) (S)
- llama.cpp now has an expert cache (`--moe-cache-mib`) that keeps the most-used experts in GPU memory and helps small batches such as generation; on Windows with CUDA, experts are pinned in place up to half of RAM minus 4 GiB — [llama.cpp docs/moe-cache.md](https://github.com/ggml-org/llama.cpp/blob/master/docs/moe-cache.md) (D)
- Expert offload only speeds things up when the model did not fit in VRAM in the first place; otherwise it is slower — [developersdigest.tech](https://www.developersdigest.tech/blog/llama-cpp-moe-offload-n-cpu-moe-vs-moe-cache-2026) (S)

### Inferences
- **E4B to proxy ratio, measured on three machines:** RTX 3060 Ti 94.8 versus 92-96 (prompt 3,538 versus 2,675-2,991); Arc B580 82.3 versus 83.7 (2,763 versus 1,954); Apple M5 Max 93.6 versus 119.9 (3,486 versus 3,220). So E4B generation = 0.8-1.0 x the table, prompt = 1.1-1.4 x.
- **Expected E4B speed, fully on the card (estimates from the table; needs 6 GB or more because the Q4 file is 5.1 GB):** GTX 1060/1660 6 GB 22-40 tokens/s; RTX 3050 6-8 GB and laptop RTX 3050/4050 35-45; RTX 2060 6 GB about 50-60; RX 6600/7600 40-60; RTX 3060 12 GB 60-77; RTX 4060/5060 8 GB 55-90 (no direct row; bracketed by the 4060 laptop, 4060 Ti and 5060 Ti); Arc A380 20-25; Arc A750/B580 40-85. Prompt processing 400-3,500 tokens/s, i.e. a 3,000-token prompt in 1-8 seconds.
- **4 GB cards (GTX 1050 Ti, GTX 1650, MX-series, laptop RTX 3050 4 GB):** the E4B does not fit whole; expect 11-20 tokens/s with a split, still two to three times a DDR4 CPU, and prompt processing in the low hundreds. A smaller quantisation or keeping the large embedding tables in RAM would be needed to fit.
- **Expected 26B speed in the hybrid layout (dense 2.9 GB on the card, 14.5 GB of experts in RAM; estimate = 0.4-0.6 x bandwidth / 0.9 GB, capped by the card):** single DDR4 module 9-16 tokens/s; dual DDR4-2666 19-28; dual DDR4-3200 23-34; dual DDR5-5600 40-55 (card-limited on anything below an RTX 3060). This matches the published range (17-33 on laptops, 25-50 on desktops). It requires 4 GB of VRAM at the very least (2.9 GB dense plus context; tight on 4 GB with a Windows desktop on the same card) and 32 GB of system RAM; with 16 GB of RAM the experts are paged from disk (section 7).
- **So the same small card multiplies the 26B by 4-8 relative to our CPU-only 4.5 tokens/s**, because the GPU removes the 2.9 GB dense read from system memory and takes over prompt processing. Of all findings this is the largest speed-up available on hardware already in the field.
- **PCIe link and CPU:** in the hybrid layout only activations cross the bus per layer, so the link generation matters little; the CPU's memory channels and core count matter most. I found no measurement of x4 versus x16 or PCIe 3 versus 4; laptops with the GPU on four lanes are untested.
- Installer pitfalls: (1) VRAM actually free, not nominal - Windows and the browser take 0.5-1.5 GB; (2) laptop "hybrid graphics": make sure the engine picks the discrete card and that the laptop is on mains (battery cut generation by 17-47% on RTX laptops in two reports ([computingforgeeks.com](https://computingforgeeks.com/best-laptop-for-local-llm/)) (S)); (3) driver age for GTX 10/16-series (no tensor cores; old CUDA builds); (4) AMD and Intel cards need Vulkan or SYCL, where flash attention and build options swing prompt speed 2-4 times; (5) system RAM of 16 GB makes the 26B hybrid page from disk even though the card is adequate; (6) single memory module halves the hybrid speed.

### Gaps
- No public llama.cpp row for the desktop GTX 1650, GTX 1050 Ti under CUDA, RTX 2060 6 GB, RTX 3050 6/8 GB, RTX 4060 8 GB desktop, RTX 5060 8 GB or any MX-series card.
- No measurement of the 26B hybrid on a 4 GB or 6 GB card; those figures come from a different MoE (Qwen3.6-35B-A3B).
- The 47.4 tokens/s (3060 Ti) and 49.6 (GTX 1080) results do not state the system RAM; the dependence on DDR4 versus DDR5 is inferred, not measured.
- No measured PCIe-link effect.

## 5. NPUs

### Takeaway
In December 2026 an NPU runs a 4B model at about 14-20 tokens/s - the same order as the integrated GPU of the same machine, sometimes a little faster in prompt processing, mainly at lower power. Each vendor needs its own runtime and model format, context is constrained (Intel's default is 1,024 prompt tokens), and none of the three is a drop-in target for a GGUF model, so the NPU is an optional optimisation for a few percent of the fleet, not a baseline.

### Cited Findings
- **Intel, OpenVINO GenAI:** the NPU pipeline uses static shapes; default maximum prompt 1,024 tokens, raised with `MAX_PROMPT_LEN`; chunked prefill for longer prompts since OpenVINO 2025.3 — [OpenVINO documentation](https://docs.openvino.ai/2025/openvino-workflow-generative/inference-with-genai/inference-with-genai-on-npu.html) (S)
- Intel NPU failure reports: prompts beyond the practical limit produce garbled output instead of an error; official Qwen3.5 int4/int8 exports fail to compile for the NPU even with the prompt bounded to 1,024; some small prompt sizes fail on the Meteor Lake NPU — [openvino.genai issue 3255](https://github.com/openvinotoolkit/openvino.genai/issues/3255); [openvino issue 41153](https://github.com/openvinotoolkit/openvino/issues/41153); [openvino issue 39610](https://github.com/openvinotoolkit/openvino/issues/39610) (S)
- Intel measured: Meteor Lake NPU (Core Ultra 5 125H): Qwen3-0.6B int4 about 21 tokens/s, first token 1.5 s; Panther Lake NPU: Llama 3.2 1B 65 tokens/s, first token 275 ms; Panther Lake Core Ultra X9 388H, Llama 3.1 8B: NPU about 20 tokens/s versus integrated GPU about 25 — [ovtool](https://pypi.org/project/ovtool/0.3.0/); [LinuxLinks](https://www.linuxlinks.com/minisforum-m2-panther-lake-mini-pc-npu/); [PCWorld](https://www.pcworld.com/article/3034214/intel-core-ultra-x9-388h-review-epic-graphics-battery-life.html) (S)
- Intel, MLPerf Client v0.6 (Core Ultra series 2): NPU 18.55 tokens/s, first token 1.09 s (model not named in the summary) — [Intel newsroom](https://newsroom.intel.com/client-computing/intel-achieves-first-only-full-npu-support-mlperf-client-v0-6-benchmark) (S)
- Google LiteRT on Core Ultra series 3: the NPU decodes Gemma 4 12B about 1.3 times faster than the integrated GPU at roughly half the energy per token; Intel reports 1.3x prefill and 1.2x decode for Gemma 4 E2B — [Google Developers Blog](https://developers.googleblog.com/run-gemma-4-faster-on-desktop-with-new-litert-accelerators/); [Intel](https://www.intel.com/content/www/us/en/developer/articles/community/litert-unlocks-core-ultra-npu-performance-for-aipc.html) (S)
- **AMD XDNA 2, FastFlowLM:** Gemma 3 4B decodes at about 18 tokens/s at 1k context and about 11 at 128k; prefill 528-926 tokens/s for 1k-32k prompts (FastFlowLM 0.9.31, performance power mode) — [FastFlowLM benchmarks](https://fastflowlm.com/docs/benchmarks/gemma3_results/) (S)
- FastFlowLM supports only XDNA 2 chips (Strix, Strix Halo, Kraken, Gorgon Point = Ryzen AI 300/400), context up to 256k tokens, Windows installer, Linux since March 2026; Gemma 4 E appears as an optional build flag; model kernels are downloaded from Hugging Face on first use; "over 10x more power-efficient than GPU-first stacks" is the vendor's claim — [ROCm/FastFlowLM](https://github.com/ROCm/FastFlowLM) (D)
- AMD's Lemonade hybrid mode instead puts prompt processing on the NPU and generation on the integrated GPU — [runaihome.com](https://runaihome.com/blog/amd-lemonade-local-llm-server-npu-gpu-guide-2026/) (S)
- **Qualcomm Hexagon, Snapdragon X Elite, Qwen3-4B (arXiv, June 2026):** NPU about 787 tokens/s prefill and 14.2 decode with a fixed 4,096-token window; CPU about 43 and 8.2; Adreno GPU about 25 and under 5 — [arXiv 2606.11257](https://arxiv.org/pdf/2606.11257) (S)
- Snapdragon X Elite: a 7B model on NPU plus CPU (AI Toolkit) about 12 tokens/s versus about 20 on the CPU alone with llama.cpp (March 2025); for contexts above 16k the CPU is currently faster than the NPU — [llama.cpp discussion 8273](https://github.com/ggml-org/llama.cpp/discussions/8273) (D); [specpicks.com](https://specpicks.com/reviews/llama-cpp-snapdragon-hexagon-npu-benchmarks-2026) (S)
- Snapdragon X2 Elite: an Adreno driver update (32.0.181.0, autumn 2026) cut llama.cpp OpenCL speed from 29.5 to 9.0 tokens/s on Qwen3-4B and from 26.8 to 5.9 on Qwen3-Coder-30B-A3B; CPU and NPU paths changed by a few percent — [wccftech](https://wccftech.com/snapdragon-x2-elite-adreno-driver-32-0-181-0-slowdown-local-ai-premiere/) (S)

### Inferences
- For a 4B model: Intel NPU (Lunar/Panther Lake) about 18-20 tokens/s versus 25 on the same machine's iGPU; AMD XDNA 2 about 18 versus 20-24 on the 880M/890M; Qualcomm about 14 versus about 20 on the CPU. The NPU is not faster in generation; its advantages are power draw, leaving the CPU and GPU free for the practice software, and (AMD, Qualcomm) fast prefill at 500-900 tokens/s.
- NPUs below the Copilot+ threshold (Meteor Lake NPU 3, AMD XDNA 1) are not usable targets: no AMD runtime support, and Intel's shows compile failures and 0.6B-class demonstrations only.
- The 26B MoE has no NPU path at all in any source found.
- Costs for an installer: separate model artefacts per vendor (OpenVINO IR, FastFlowLM kernels, Qualcomm QNN binaries) rather than one GGUF; a first-run download that conflicts with fully offline installation; fixed or limited context; silent garbling rather than errors when limits are exceeded. With Copilot+ machines at perhaps 3-8% of the fleet, the engineering return is low compared with using the iGPU of the same machines.

### Gaps
- No measured tokens/s for a 4B model on Intel NPU 4 or NPU 5 specifically (only 0.6B, 1B and 8B points), and none for Gemma 4 E4B on any NPU on Windows.
- No Snapdragon X2 Elite NPU figure for a 4B model; no independent power measurement comparing NPU and iGPU on the same model.
- MedGemma-specific NPU packages: none found.

## 6. Apple Silicon

### Takeaway
Apple's unified memory makes every Mac behave like a PC with a mid-range GPU: the E4B runs at roughly 11-25 tokens/s on base M1-M5 chips and 45-100 on Pro/Max chips; the 26B needs 24 GB or more and then gives about 20-23 tokens/s on base chips and 40-58 on Pro/Max. 8 GB and 16 GB Macs cannot hold the 26B.

### Cited Findings
- Llama 2 7B Q4_0, llama.cpp Metal (prompt / generation tokens/s, memory bandwidth): M1 108-118 / 14.2 (68 GB/s); M2 146-180 / 21.7 (100); M3 187 / 21.3 (100); M4 221 / 24.1 (120); M5 723 / 31.9 (154); M1 Pro 233-266 / 36; M2 Pro 294-341 / 38-39; M3 Pro 269-342 / 30.7 (150); M4 Pro 364-440 / 50-51 (273); M5 Pro 1,340-1,621 / 66-68 (307); M1 Max 400-530 / 55-61; M4 Max 714-886 / 70-83; M5 Max 3,220 / 119.9 (M5 rows use a newer build) — [llama.cpp Apple thread](https://github.com/ggml-org/llama.cpp/discussions/4167) (D)
- Gemma 4 E4B Q4_K_M, llama.cpp Metal, M5 Max 36 GB, 9 May 2026: pp512 3,486, tg128 93.6; at 16k context 1,792 and 81.6 — [gist](https://gist.github.com/selfup/8954c1850d9103dce94e8d191f57a119) (D)
- Gemma 4 E4B, LiteRT-LM: M4 Max CPU 27 and GPU 101 tokens/s (Google); M4 Pro GPU 44.6, 82.8 with multi-token prediction — [Google AI Edge](https://ai.google.dev/edge/litert-lm/models/gemma-4); [iprajax/gemma4-mtp](https://github.com/iprajax/gemma4-mtp) (S)
- Gemma 4 26B-A4B Q4, llama.cpp Metal: M1 Max 64 GB 298 prompt / 58.2 generation, 72.2 with a draft head; another M1 Max report about 395 / 40; M4 Pro 112 / 40.2 (45.3 with draft), 13 GB used; MLX on M1 Max 45.8 — [Kyle Howells](https://ikyle.me/blog/2026/how-to-setup-a-local-coding-agent-on-macos); [Hacker News](https://news.ycombinator.com/item?id=47651540); [glaforge.dev](https://glaforge.dev/posts/2026/07/25/running-gemma-4-locally-on-mac-benchmarking-qxotic-jinfer-llama-cpp-mlx-and-connecting-java-25-with-langchain4j/) (S)
- 26B on base chips with 24 GB: about 20-23 tokens/s on M2/M3 (a blog table; partly estimated) — [gemma4-ai.com](https://gemma4-ai.com/blog/gemma4-mac-performance) (S)
- A 17.3 GB MoE (Qwen3-30B-A3B) on an M1 with 16 GB through Ollama: 1.7 tokens/s, "functional but slow" (Aug 2026) — [llama.cpp discussion 27149](https://github.com/ggml-org/llama.cpp/discussions/27149) (D)

### Inferences
- On base and Pro chips generation runs at about 0.8 x bandwidth / bytes per token (M1 0.80, M2 0.83, M4 0.77, M5 0.79 on the proxy), better than any PC path; on Max chips compute becomes the limit (0.58).
- E4B on base chips (estimate, 0.8-1.2 x the proxy): M1 11-17, M2/M3 17-26, M4 19-29, M5 25-38 tokens/s; prompt processing 100-250 on M1-M4, about 700 or more on M5.
- 8 GB Macs: E4B only, and tight. 16 GB: E4B comfortably; the 26B pages from disk at under 2 tokens/s. 24-48 GB: both.
- Relevance is low where the practice software is Windows-only.

### Gaps
- No measured E4B figure on a base M1-M4 chip with llama.cpp; no measured 26B figure on a 24 GB base-chip Mac from a primary source.

## 7. Disk

### Takeaway
While the model fits in free RAM the disk matters only for the first load: roughly 10-25 s from NVMe, 30-60 s from a SATA SSD and several minutes from a hard disk for our files. It becomes decisive when the 26B is larger than free RAM (every 16 GB machine): each token then needs up to 0.9 GB of small scattered reads, plain memory-mapping collapses to 1-2 tokens/s even on NVMe, and only direct, expert-aware reads on an NVMe drive keep it usable; SATA and hard disks do not.

### Cited Findings
- Controlled load-time test (10 August 2026): a 19.92 GiB model, llama.cpp server, 10 cold loads per drive with the file cache cleared: NVMe about 25.7 s, SATA SSD about 58 s; time to first token after loading identical (about 0.18 s) — [bestin-it.com](https://bestin-it.com/nvme-vs-sata-llm-model-loading/) (S)
- llama.cpp's load path tops out around 1.3-2.0 GB/s whatever the drive's rated speed — [runaihome.com](https://runaihome.com/blog/nvme-ssd-local-ai-model-loading-2026/) (S)
- Modelled, not measured: a 38-40 GB model takes 6-10 s on fast NVMe, 72-73 s on SATA, 195 s to over 4 minutes on a hard disk — [openclawdc.com](https://openclawdc.com/blog/how-much-storage-for-local-models/); [gigagpu.com](https://gigagpu.com/model-loading-time-gpu-storage/) (S)
- llama.cpp MoE cache documentation: when memory-mapped experts exceed 1.2 times available memory, llama.cpp reads missing experts straight from disk with direct I/O (8 reader threads; unbuffered overlapped reads on Windows); below that it keeps mmap because the page cache still holds most experts used in generation; "mmap page faults are taken one at a time, far below disk speed" — [docs/moe-cache.md](https://github.com/ggml-org/llama.cpp/blob/master/docs/moe-cache.md) (D)
- Measured effect of direct reads: a 106.6 GB MoE on 32 GB of RAM, PCIe 4.0 NVMe: prompt processing 35 to about 140 tokens/s, disk reads 1.1 to 4.1-4.9 GB/s — [llama.cpp issue 29130](https://github.com/ggml-org/llama.cpp/issues/29130) (S)
- Plain mmap under heavy oversubscription (68 GB model, 16 GB RAM, 12 GB VRAM): page-cache thrashing, about 1.5 tokens/s — [llama.cpp pull request 31469](https://github.com/ggml-org/llama.cpp/pull/31469) (S)
- A 30B-A3B model (17.3 GB file; 15.75 GB of experts) on a 16 GB M1: Ollama 1.7 tokens/s; expert-aware streaming prototype with NVMe at 3-6 GB/s: 2.2-2.4 tokens/s at 50% cache hits, 2.9-3.8 at 75%, 3.5-4.1 at 88%, 4.46 when everything is cached (compute ceiling 4.4 on that CPU) — [llama.cpp discussion 27149](https://github.com/ggml-org/llama.cpp/discussions/27149) (D)
- Layout matters: in a standard GGUF one expert's data is spread over 6,912 pages; repacked contiguously it is 192 pages (36 times fewer) — [llama.cpp discussion 27149](https://github.com/ggml-org/llama.cpp/discussions/27149) (D)
- Expert cache size versus speed, Qwen3.6-35B-A3B Q4 on a 36 GB Mac (Nov 2026): 2 GiB cache about 5.5 tokens/s, 10 GiB about 13, 14 GiB about 19 — [llama.cpp discussion 27149](https://github.com/ggml-org/llama.cpp/discussions/27149) (D)

### Inferences
- **Load time for our files (estimate from the controlled test, about 0.78 GB/s NVMe and 0.34 GB/s SATA effective):** E4B 5.1 GB: about 7 s NVMe, 15 s SATA SSD, 40-60 s hard disk; 26B 17 GB: about 22 s NVMe, 50 s SATA SSD, 2-3 minutes hard disk. Second loads are near-instant while the file stays in the Windows cache - which it will not on an 8-16 GB machine running other software.
- **26B on a 16 GB machine (estimates):** with Windows and the practice software holding 6-8 GB, about 8-10 GB remain; the dense 2.9 GB must stay resident, leaving 5-7 GB for 14.5 GB of experts (a third to a half). Experts are not used uniformly, so the hit rate will be higher than that fraction, perhaps 60-85%. Each token reads 240 experts of about 3.8 MB (0.9 GB); the missing 15-40% is 0.14-0.36 GB per token. Ceiling from the disk alone: NVMe at 2-3 GB/s effective 6-20 tokens/s (so the CPU, at 4-7, remains the limit only with direct, parallel reads); SATA SSD at about 0.5 GB/s 1.4-3.6 tokens/s; hard disk at about 100 random reads/s 0.1-0.3 tokens/s. With plain mmap, expect 1-2 tokens/s even on NVMe (two independent reports).
- A hard disk is disqualifying for the 26B-larger-than-RAM case and merely slow for loading; a SATA SSD is acceptable for the E4B and for the 26B only when it fits in RAM.
- Installer checks: drive type (NVMe / SATA SSD / HDD) and a short random-read test; free RAM with the practice software running, not installed RAM; free disk space (17 GB plus temporary copies); whether real-time antivirus scanning or disk encryption sits on the model file path (not measured in any source, but both intercept exactly this kind of read); expert-contiguous file layout if paging is expected.

### Gaps
- No measurement on a SATA SSD or a hard disk of an MoE paged from disk; all streaming numbers are NVMe or Apple internal storage.
- No Windows-specific measurement of the direct-I/O path, and none of antivirus or BitLocker overhead on model reads.
- No data on how many office PCs still boot from a hard disk.
