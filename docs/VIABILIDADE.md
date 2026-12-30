# MeuLab Browser: estudo de viabilidade

Data da pesquisa: 2026-12-29. Alvo: Lumia 640 RM-1109, Windows 10 Mobile 10.0.15063, ARMv7 (Thumb-2), Cortex-A7 x4 1,2 GHz, Adreno 305 (D3D11 FL 9_3), 1 GB de RAM. App UWP instalado por sideload. Sem desbloqueio de bootloader e sem alteração de firmware.

**Limites deste estudo.** Nada foi compilado nem executado no aparelho. O que os projetos comunitários afirmam funcionar é autodeclarado. Os testes de rede contra APKPure e APKMirror foram feitos do Mac, não do Lumia. "Não confirmado" significa que não achei fonte.

## 0. Conclusões principais

1. **Já existem motores modernos rodando em Windows 10 Mobile** (projetos de 2026): Chromium 150 (Venetium), Chromium 156 (Rhénium), Gecko 155 (gecko-w10m) e WebKit (Apotheosis; Revenant, arquivado). Escrever ou portar um motor do zero não se justifica.
2. **A restrição "VS2017 v141 + SDK 15063" é incompatível com compilar qualquer motor moderno.** Os ports usam VS 2022 17.14 (MSVC 14.44, o último com ferramentas ARM32), clang/LLVM 22 ou 23, SDKs 19041/22621 para bibliotecas ARM32 e Rust nightly. O VS2017 serve, no máximo, para a casca.
3. **Interop unlock é exigido** por Venetium e gecko-w10m (capacidade `codeGeneration`, para o JIT). Não é desbloqueio de bootloader nem troca de firmware. Pelo registro local de 2026-12-28, este Lumia 640 **já está com interop unlock** (Interop Tools; o Megler roda nele). Não verifiquei no aparelho.
4. **No EdgeHTML puro não há como cumprir o requisito.** As APIs de interceptação e injeção antecipada do WebView só existem a partir do build 17763.
5. **APKPure e APKMirror: a causa provável não é TLS nem certificado**, e sim o desafio do Cloudflare. É hipótese: não reproduzi no aparelho.

## 1. Matriz comparativa

Notas qualitativas minhas, a partir das fontes das seções seguintes.

| Opção | Viabilidade | Complexidade | Desempenho no 640 | Compatibilidade | Manutenção | Memória (limite ~390 MB) | Licença | Veredito |
|---|---|---|---|---|---|---|---|---|
| A. Casca sobre WebView EdgeHTML 15 | Certa | Baixa | Boa | Ruim | Nenhuma atualização | Melhor | Do sistema | Só como modo leve. Não cumpre o requisito |
| B. EdgeHTML + polyfills/transpilação | Parcial | Alta | Ruim | Ruim a média | Frágil | Média | Própria | Descartar |
| C. Chromium 150 (Venetium) | Alta: README relata uso diário num Lumia 650 (FL 9_3, 1 GB) | Média (fork); altíssima (rebase) | Lenta a média | Alta | Depende de 1 ou 2 pessoas | Apertada | GPL-3.0 + BSD | **Candidato principal** |
| D. Gecko 155 (gecko-w10m) | Alta: pacotes publicados | Média; alta para rebase | Lenta a média | Alta | Depende de 1 pessoa | Apertada (há relato de app encerrado num Lumia 650) | MPL-2.0 no motor; o repositório do port não declara licença | **Candidato a comparar** |
| E. Chromium 156 (Rhénium) | Média: 640 nunca testado, renderização por CPU | Média | Ruim no 640 | Alta | Projeto novo | Apertada | BSD-3 | Acompanhar |
| F. WebKit (Apotheosis / Revenant) | Média | Alta | Média a ruim | Média a alta | Revenant arquivado; Apotheosis ativo | Apertada (Revenant: ~350 MB em uso, OOM) | MIT / LGPL-2.1 | Reserva |
| G. Servo | Baixa: só 64 bits declarado | Altíssima | Desconhecido | Média | Upstream ativo | Desconhecida | MPL-2.0 | Descartar |
| H. Ladybird/LibWeb | Baixa: sem ARM32, C++23, Qt | Altíssima | Desconhecido | Média, pré-lançamento | Upstream ativo | Desconhecida | BSD-2 | Descartar |
| I. NetSurf / Dillo / litehtml | Média (não há port UWP que eu tenha achado) | Média a alta | Ótima | Muito baixa em sites com JS | Boa | Ótima | GPL / BSD | Não serve aos sites alvo |
| J. Ultralight / Sciter | Baixa: ARM32 UWP não oferecido ou não confirmado | n/a (binário fechado) | n/a | n/a | n/a | n/a | Comercial | Descartar |
| K. WebView2 | **Nula** | n/a | n/a | n/a | n/a | n/a | n/a | Descartar |
| L. Renderização remota própria (Chromium no servidor, pixels ou H.264) | Alta | Média | Boa em leitura, latência em rolagem | Alta (anti-bot pode barrar) | Fácil no servidor | Muito boa | Livre | **Plano B / modo alternativo** |
| M. Tipo Opera Mini (snapshot de DOM/vetores) | Média | Alta | Boa | Média | Média | Boa | Própria | Não compensa frente a L |

## 2. Recomendação

1. **Fase 0, sem código de produto (1 a 2 dias de teste no aparelho).** Instalar no 640 os pacotes publicados do Venetium e do gecko-w10m e medir: abre APKPure e APKMirror? passa o desafio do Cloudflare? baixa um APK? tempo de carga, memória, travamentos. Requer OK do usuário (ver aviso abaixo).
2. **Fase 1.** Escolher o motor pelo resultado, fixar um commit e reproduzir o build numa VM Windows x64 com o toolchain do projeto (não VS2017). Venetium pede cerca de 45 GB livres em Windows x64; gecko-w10m cerca de 25 GB para o motor. No MacBook M3 a VM é Windows 11 ARM64, com emulação x64: **não confirmei** que esses builds funcionam assim. Plano alternativo: máquina ou CI x64 (o Apotheosis publica pacotes por GitHub Actions).
3. **Fase 2.** O "MeuLab Browser" vira a casca e a identidade visual sobre o motor (fork). Sendo fork do Venetium, o resultado é GPL-3.0.
4. **Plano B** se o motor local for inutilizável: renderização remota no servidor do usuário.

**Aviso de segurança.** Os ports rodam o motor inteiro **em um único processo, sem sandbox de renderização**. Uma falha explorada numa página atinge todo o app, inclusive cookies e senhas, num aparelho com interop unlock e, no caso do gecko-w10m, acesso amplo ao sistema de arquivos declarado. São binários de terceiros assinados com certificado próprio; prefira compilar do código ou ao menos não usar contas sensíveis nos testes. Versões antigas de motor acumulam vulnerabilidades públicas.

# Parte I: motores de renderização completos

## 3. EdgeHTML 15 e WebView UWP no 15063

### 3.1 Recursos da web ausentes
Dados de [caniuse](https://github.com/Fyrd/caniuse/blob/main/data.json) (2026-12-17) e [MDN browser-compat-data 8.1.14](https://unpkg.com/@mdn/browser-compat-data/data.json) (2026-12-17); acesso em 2026-12-29.

| Recurso | Edge 15 |
|---|---|
| ES2015, async/await, fetch, Promise, Proxy, Brotli, HTTP/2 | sim (ES2015 com ressalvas) |
| Spread/rest de objeto (ES2018), `for await`, grupos nomeados em RegExp | não (só 79) |
| `?.`, `??` | não (só 80) |
| `Promise.finally` | não (18) |
| `import()` dinâmico, BigInt, campos de classe, `globalThis`, `Array.flat`, `Object.fromEntries` | não (79) |
| ES modules | desligado por padrão |
| AbortController | não (16) |
| CSS Grid | parcial (sintaxe antiga `-ms-`); o padrão chegou no 16 |
| CSS Custom Properties | parcial |
| IntersectionObserver | parcial |
| Custom Elements v1, Shadow DOM | não |
| WebAssembly | atrás de flag, desligado; padrão no 16 |
| `<dialog>`, ResizeObserver, `:focus-visible`, `position: sticky`, flexbox `gap`, `:has()`, container queries, cascade layers, nesting | não |
| `<details>` | não |
| WebP | não (chegou no 18) |
| AVIF | não |
| Service Workers | desligado |
| TLS 1.3 | não |

Um único `?.` num bundle gera erro de sintaxe e deixa a página em branco. Isso explica boa parte dos "sites que não carregam", mas não confirmei em nenhum site específico.

### 3.2 API do WebView
- `WebResourceRequested` (substitui respostas): **introduzido no 10.0.17763** ([doc](https://learn.microsoft.com/en-us/uwp/api/windows.ui.xaml.controls.webview.webresourcerequested), página datada 2017-02-08). Indisponível no 15063.
- `WebViewControl.AddInitializeScript` (script antes dos scripts da página): **17763** ([doc](https://learn.microsoft.com/en-us/uwp/api/windows.web.ui.interop.webviewcontrol.addinitializescript)). Indisponível. O `InvokeScriptAsync` não garante o momento de execução (mesma página).
- Processo separado (`WebViewExecutionMode.SeparateProcess`): **17134** ([doc](https://learn.microsoft.com/en-us/uwp/api/windows.ui.xaml.controls.webviewexecutionmode)). Indisponível: o WebView conta na memória do app.
- `NavigateWithHttpRequestMessage`: só GET/POST; os cabeçalhos extras vão também nas requisições filhas ([doc](https://learn.microsoft.com/en-us/uwp/api/windows.ui.xaml.controls.webview.navigatewithhttprequestmessage)). Uma API do WebView para trocar o User-Agent de todos os recursos: **não confirmada** (a técnica comunitária com `UrlMkSetSessionOption` não foi verificada).
- `NavigateToLocalStreamUri` + `IUriToStreamResolver` ([doc](https://learn.microsoft.com/en-us/uwp/api/windows.ui.xaml.controls.webview.navigatetolocalstreamuri)): permite servir conteúdo gerado pelo app, mas sob a origem `ms-local-stream://`. Inferência: isso quebra cookies, CORS, mesma origem e desafios anti-bot; não serve para reescrever sites reais em HTTPS.
- Downloads: o app teria de tratar `UnviewableContentIdentified` e baixar por conta própria (não testado).

### 3.3 TLS e certificados no Schannel 15063
- TLS 1.3: **não suportado**; só a partir do Windows 11 e Server 2022 ([Protocols in TLS/SSL](https://learn.microsoft.com/en-us/windows/win32/secauthn/protocols-in-tls-ssl--schannel-ssp-), 2025-03-20).
- Suítes padrão da 1703: ECDHE/DHE/RSA com AES-GCM e AES-CBC; **sem ChaCha20-Poly1305** ([lista](https://learn.microsoft.com/en-us/windows/win32/secauthn/tls-cipher-suites-in-windows-10-v1703), 2024-06-26).
- Curvas padrão (1607+): curve25519, P-256, P-384 ([doc](https://learn.microsoft.com/en-us/windows/win32/secauthn/tls-elliptic-curves-in-windows-10-1607-and-later), 2020-06-10).
- ISRG Root X1 é confiável em Windows XP SP3+ **com atualização automática de raízes** ([Let's Encrypt](https://letsencrypt.org/docs/certificate-compatibility/), 2025-01-19). As raízes novas ISRG YE/YR ainda não são amplamente confiáveis; as cadeias padrão sobem até X1 ([certificados](https://letsencrypt.org/certificates/), atualizada 2026-11-11).
- **Não confirmado:** se o Windows 10 Mobile ainda recebe raízes automaticamente e quais raízes estão neste aparelho. Verificar no Lumia.
- Motores com TLS próprio (NSS no Gecko, BoringSSL no Chromium) contornam o Schannel.

## 4. WebView2 no Windows 10 Mobile / ARM32: não existe
- Sistemas suportados começam no Windows 10 **1709** ([doc](https://learn.microsoft.com/en-us/microsoft-edge/webview2/), 2025-06-10).
- O Runtime tem instaladores X86, X64 e ARM64; não há ARM32 ([distribuição](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/distribution), 2024-06-27).

## 5. Chromium / CEF / Blink
- CEF oficial publica `windows32`, `windows64`, `windowsarm64`; **não há Windows ARM32** ([índice](https://cef-builds.spotifycdn.com/index.json), 2026-12-29).
- Chromium nunca teve suporte oficial a Windows ARM32, segundo relatos de mantenedores comunitários ([Thorium-WOA #1](https://github.com/Alex313031/Thorium-WOA/issues/1)); não achei anúncio oficial. Base ARM32 comunitária: [Supermium](https://github.com/win32ss/supermium) e [hamed7ir/venetium](https://github.com/hamed7ir/venetium) (GPL-3.0, v1.4 em 2026-11-24).
- JIT do V8 em AppContainer: funciona com memória W^X via `VirtualAllocFromApp`/`VirtualProtectFromApp` e a capacidade `codeGeneration` (fontes abaixo).

### 5.1 [Venetium W10M](https://github.com/Computershik73/venetium-w10m)
Criado 2026-10-25, último release 150.7871.222.79 em 2026-10-29, appx ARM de ~122 MB, GPL-3.0.
- README: "usável, inicial"; uso diário em HP Elite x3 e **Lumia 650 (FL 9_3, 1 GB)**.
- Declara: 15063 ou mais novo (testado no 15254); interop unlock; JIT; ANGLE em D3D11; H.264 por hardware até 1080p30; extensões MV3; bloqueador de anúncios; downloads; descarte de abas por memória.
- Atenção: o [BUILD-STATUS](https://github.com/Computershik73/venetium-w10m/blob/main/docs/BUILD-STATUS.md) marca várias partes (GPU, gestão de memória) como "compilado, não testado" em versões 222.19 a 222.21, anteriores aos releases atuais. O documento pode estar defasado.
- Build: VS 2022 17.14, SDK 26100 + 22621, clang/LLVM 22, Rust nightly, ~45 GB.
- Há um fork, [Chrometro](https://github.com/GalacticHorizonsLLC/Chrometro) (atualizado 2026-12-20).

### 5.2 [Rhénium](https://github.com/Doalou/Rhenium)
Chromium 156, v0.5.0 (2026-11-09), appx ~93 MB, BSD-3. Alvo Lumia 950; **650 e 640 não testados**; renderização por CPU; sem sandbox. Há uma [issue aberta](https://github.com/Doalou/Rhenium/issues/1) de falha na inicialização num 950. O manifesto declara `codeGeneration` sem prefixo `rescap:` e o leia-me pede só o modo desenvolvedor, mas a própria documentação diz que a capacidade só foi testada em aparelho desbloqueado.

## 6. Gecko / Firefox / Goanna
- Firefox Metro (WinRT) foi cancelado antes do 1.0 ([Mozilla, 2014-03-14](https://blog.mozilla.org/futurereleases/2014/03/14/metro/)).
- Conversão do Firefox para UWP: apenas investigação ([bug 1162562](https://bugzilla.mozilla.org/show_bug.cgi?id=1162562)). Gecko oficial em Windows ARM32: nenhum que eu tenha achado; GeckoView é para Android.
- **[gecko-w10m](https://github.com/Computershik73/gecko-w10m)**: Firefox 155.0.1, JIT, processo único, release v155.0.1.186 (2026-10-16), ~110 MB. `MinVersion` 10.0.10586. O INSTALL exige interop unlock: `codeGeneration` e acesso total a arquivos (`broadFileSystemAccess`, `unrestrictedFileSystemAccess`). Repositório **sem arquivo de licença reconhecido** pelo GitHub; o motor é MPL-2.0. Confirmar antes de fazer fork da casca.
- Goanna/Pale Moon: os builds Windows listados são x86/x64 ([Pale Moon](https://www.palemoon.org/)). [FoxM](https://github.com/zakooi/foxm) se declara port Goanna/Gecko para W10M (2026, 0 estrelas, não avaliado).

## 7. WebKit
- WebKit 2.54 removeu o JIT ARMv7; em 32 bits resta o interpretador CLoop ([relato downstream](https://github.com/OrchardLinux/packages/issues/130) com queda de ~8,5x num benchmark; [Igalia 2026](https://speakerdeck.com/mariospr/igalia-and-webkit-status-update-and-plans-2026)). Futuro ruim para ARM32.
- **[Project Apotheosis](https://github.com/MoonlightLabCN/Project-Apotheosis)**: WebKit moderno em UWP ARM32, MIT, ativo (preview 0.9.0.27 em 2026-12-24), alvo Lumia 950. ANGLE FL9_3; o README diz que o **JIT nunca foi habilitado em build distribuído**. O release avisa que o comportamento no aparelho ainda precisa de validação.
- **[Revenant](https://github.com/Starkka15/revenant-browser-w10m)**: WebKit 2.36.8 (porte do WinCairo), **testado num Lumia 640 XL**, JIT com LLInt e DFG, LGPL-2.1, **arquivado**, recomenda o gecko-w10m. Problemas declarados: páginas lentas, fechamento em páginas com muita mídia, ~350 MB em uso, só H.264.
- WPE e WinCairo oficiais para UWP ARM32: não há.

## 8. Ladybird, Servo, NetSurf, Dillo, litehtml, Ultralight, Sciter

| Motor | Estado ARM32 Windows / v141 | Linguagem | Licença | Sites modernos |
|---|---|---|---|---|
| [Ladybird](https://github.com/LadybirdBrowser/ladybird/blob/master/Documentation/BuildInstructionsLadybird.md) (release 2026.52.1, 2026-12-28) | Windows via Clang-CL; ARM32 não citado; v141 não | C++23, Qt 6.10+ | BSD-2 | Em desenvolvimento, pré-lançamento |
| [Servo](https://github.com/servo/servo) (v0.9.0, 2026-12-11) | README lista só plataformas de 64 bits; UWP foi [investigado](https://github.com/servo/servo/issues/22729) no passado | Rust | MPL-2.0 | Parcial |
| [NetSurf](https://www.netsurf-browser.org/about/) (ativo) | Port UWP não encontrado | C | GPL-2 (de memória) | JS por Duktape; CSS/DOM limitados |
| [Dillo](https://dillo-browser.org/) (3.2.0, 2025-01-18) | Windows só via Cygwin | C/C++ | GPL-3.0 | Sem JavaScript (de memória) |
| [litehtml](https://github.com/litehtml/litehtml) (v0.10, 2026-06-13) | Biblioteca de layout; C++17, que o VS2017 cobre em parte | C++17 | BSD-3 | Sem JS; não é navegador |
| [Ultralight](https://ultralig.ht/pricing/) | SDK Windows x64; sem ARM32 | C++ | Comercial | Baseado em WebKit |
| [Sciter](https://sciter.com/) | **Não confirmado** (site respondeu 403) | C++ | Comercial (de memória) | Motor para interfaces de apps, não navegador |

# Parte II: interpretadores JavaScript (não são navegadores)

Um motor JS executa ECMAScript. Não faz parsing de HTML, CSS, layout, pintura, DOM, rede nem APIs da web. Trocar o motor JS não se encaixa no WebView: não há como substituir o Chakra por dentro dele.

| Motor | Situação | Nível | Licença |
|---|---|---|---|
| [QuickJS](https://bellard.org/quickjs/) / [quickjs-ng](https://github.com/quickjs-ng/quickjs) (v0.19.0, 2026-12-23) | Só interpretador, sem JIT | ES2025 (QuickJS) | MIT |
| [Duktape](https://duktape.org/) (2.7.0, 2022) | Muito compacto | ES5.1 + parte do ES2015/16 | MIT |
| [Hermes](https://github.com/facebook/hermes) | Voltado a React Native; ARM32 UWP não confirmado | Subconjunto do ES | MIT |
| [JerryScript](https://jerryscript.net/) (3.0.0, 2024) | Para microcontroladores | Para IoT | Apache-2.0 |
| [ChakraCore](https://github.com/chakra-core/ChakraCore) (1.11.24, 2020) | README: x86 e ARM no Windows; sem releases desde 2020 | Antigo | MIT |

Uso possível no projeto: scripts de usuário ou transpilação em servidor. Não resolve compatibilidade.

# Parte III: bibliotecas auxiliares

## 9. TLS para UWP ARM32
Úteis para downloads e proxy próprios. Não mudam o TLS usado pelo WebView.

| Biblioteca | UWP ARM32 | Manutenção | Licença |
|---|---|---|---|
| OpenSSL | Alvo [`VC-WIN32-ARM-UWP`](https://github.com/openssl/openssl/blob/master/Configurations/50-win-onecore.conf); o comentário do arquivo indica teste limitado em ARM32. Usado no Revenant (3.x) | 4.1.1 (2026-12-01) | Apache-2.0 |
| Mbed TLS | README testa VS2017; alvo UWP não documentado nele | 4.3.0 (2026-11-16); vcpkg 3.6.8 | Apache-2.0 ou GPL-2.0 (de memória) |
| BoringSSL | Compila dentro dos ports Chromium; uso avulso não confirmado; sem API estável | 0.20261208.0 | Apache-2.0 |
| wolfSSL | O [vcpkg marca `!uwp`](https://github.com/microsoft/vcpkg/blob/master/ports/wolfssl/vcpkg.json) | 5.9.6 (2026-12-20) | GPLv3 ou comercial ([licença](https://wolfssl.com/license/)) |
| libcurl | Porta no vcpkg sem exclusão de UWP; build ARM32 não testado | 8.24.0 (2026-12-09) | curl (tipo MIT) |

O vcpkg tem o triplet comunitário `arm-uwp`; ausência de exclusão não prova que a porta compila. Para VS2017, fixar versões antigas do vcpkg e das bibliotecas (não testado). Sem biblioteca própria, o `Windows.Web.Http` fica preso ao Schannel (TLS 1.2 no máximo).

## 10. Renderização remota

| Projeto | Desenho | Estado | Licença |
|---|---|---|---|
| [Opera Mini](https://dev.opera.com/articles/opera-mini-and-javascript/) | Servidor executa JS e envia OBML, um "retrato interativo"; cada interação volta ao servidor; scripts pausados após ~5 s | Fechado | Proprietário |
| [LBrowser](https://github.com/Storik4pro/LBrowser) | **Cliente W10M pronto**; PC Windows 10/11 renderiza e transmite imagem e áudio | Último push 2025-06 | Apache-2.0 |
| [WRP](https://github.com/tenox7/wrp) | Chromium no servidor; imagem GIF/PNG/JPG com mapa clicável, ou HTML simplificado | 4.16.0 (2026-12-25) | Apache-2.0 |
| [Browservice](https://github.com/ttalvitie/browservice) | Imagens para navegadores antigos | **Sem manutenção desde 2026-09-11** | MIT |
| [Browsh](https://github.com/browsh-org/browsh) | Firefox headless reduzido a texto/terminal | 1.8.3 (2024-01) | LGPL-2.1 |
| [Neko](https://github.com/m1k1o/neko) | Navegador em contêiner via WebRTC | 3.2.0 (2026-10-15) | Apache-2.0 |
| [CDP `Page.startScreencast`](https://chromedevtools.github.io/devtools-protocol/tot/Page/#method-startScreencast) | Quadros `jpeg` ou `png`, qualidade e tamanho máximo ajustáveis; experimental | Parte do Chromium | n/a |

**Desenho sugerido (inferência, não testado):** cliente UWP C# nativo; WebSocket sobre TLS 1.2; blocos JPEG (decodificador do sistema) para leitura e H.264 (decodificador de hardware via `MediaStreamSource`) para rolagem e vídeo; 360x640 ou 720x1280; toque e teclado de volta em mensagens pequenas. Neko depende do WebRTC do cliente: compatibilidade com o EdgeHTML 15 não verificada, e o cliente web dele provavelmente usa JS novo demais.

Custos: o servidor vê todo o tráfego e as senhas; exige autenticação e não pode ficar aberto; o IP e o Chromium automatizado podem cair em desafios do Cloudflare, que [não suporta navegadores automatizados](https://developers.cloudflare.com/cloudflare-challenges/reference/supported-browsers/) (2026-08-18). Não modificar serviços existentes no servidor sem autorização.

# Parte IV: plataforma e projetos

## 11. Memória e JIT no AppContainer
- Tabela da Microsoft para apps Windows Runtime 8.1: **390 MB em aparelhos de 1 GB** (825 MB em 2 GB, 185 MB em 512 MB) ([doc](https://learn.microsoft.com/en-us/previous-versions/windows/apps/jj681682(v=vs.105)), 2016-05-20). É documentação do Phone 8.1, não do W10M.
- Confirmação indireta no W10M: comentário em [`vw_memory.cc`](https://github.com/Computershik73/venetium-w10m/blob/main/engine/venetium_w10m/browser/vw_memory.cc) do Venetium diz que um aparelho de 1 GB dá ao app 390 MB no total (medido num Lumia 650 pelo gecko-w10m), e que no limite o sistema encerra o app.
- Medir no 640: `MemoryManager.AppMemoryUsageLimit` ([doc](https://learn.microsoft.com/en-us/uwp/api/windows.system.memorymanager.appmemoryusagelimit), sem valores numéricos). Um valor maior via capacidade ou registro: não confirmado.
- Espaço de endereçamento de 32 bits também limita (o Venetium reduziu uma reserva de 512 MB para 96 MB).
- JIT: `VirtualProtectFromApp` só permite páginas executáveis com `codeGeneration`; leitura+escrita+execução simultâneas são proibidas ([doc](https://learn.microsoft.com/en-us/windows/win32/api/memoryapi/nf-memoryapi-virtualprotectfromapp), 2018-12-05). A Microsoft lista `codeGeneration` entre as capacidades **gerais** ([doc](https://github.com/MicrosoftDocs/windows-dev-docs/blob/docs/uwp/packaging/app-capability-declarations.md), 2025-12-10), mas os ports a declaram como `rescap:` e exigem interop unlock. Se a declaração simples funciona num 15063 bloqueado: não confirmado.
- Sem processos filhos e sem janelas Win32 clássicas: os motores precisam rodar em processo único ([nota do port](https://github.com/Computershik73/venetium-w10m#why-it-is-not-just-venetium-in-an-appx)).

## 12. Projetos comunitários ativos (2022 a 2026)
| Projeto | Motor | Última atividade |
|---|---|---|
| Venetium W10M, Chrometro | Chromium 150 | 2026-10 / 2026-12 |
| Rhénium | Chromium 156 | 2026-11 |
| gecko-w10m | Gecko 155 | 2026-10 |
| Apotheosis | WebKit | 2026-12 |
| Revenant | WebKit 2.36 | arquivado, 2026-11 |
| [edge-minus](https://github.com/javalikescript/edge-minus), [WinPhoneBrowser](https://github.com/puspitaxiv/WinPhoneBrowser) | EdgeHTML (WebView) | 2026 |
| LBrowser | remoto | 2025-06 |
| [Megler](https://github.com/Computershik73/megler-w10m) | Camada Android própria; WebView Android Chromium 128 | 2026-12 |

- **Astoria** (subsistema Android da Microsoft): cancelado em 2016 ([PCWorld](https://www.pcworld.com/article/419827/microsoft-kills-project-astoria-the-tool-designed-to-port-android-apps-to-windows-10.html)). Segundo registro local, só existiu até o build 10570.
- **Megler** (GPL-3.0, 15063+): pelo registro local de 2026-12-28, roda neste Lumia 640 com Play Store e Google Maps. Possível atalho a testar na Fase 0: um navegador Android (ou o próprio WebView 128) dentro do Megler. Desempenho e compatibilidade como navegador: não avaliados.

## 13. APKPure e APKMirror (teste de 2026-12-29, do Mac)
Método: `openssl s_client` limitado a TLS 1.2, às suítes ECDHE/DHE-GCM/SHA256-384 da lista da 1703 e às curvas X25519/P-256/P-384; e `curl`. **Não é o Schannel nem o aparelho.**

| | apkpure.com | www.apkmirror.com |
|---|---|---|
| Handshake TLS 1.2 | OK (ECDHE-RSA-AES128-GCM-SHA256) | OK (ECDHE-ECDSA-AES128-GCM-SHA256) |
| Cadeia | Sectigo R46, cross-assinada por USERTrust RSA | Google Trust Services WE1 / R4, cross-assinada por GlobalSign Root CA |
| Resposta ao curl | 403, `cf-mitigated: challenge` (Cloudflare) | 403, servidor Cloudflare (tipo de bloqueio não identificado) |

O Cloudflare declara [suporte limitado](https://developers.cloudflare.com/cloudflare-challenges/reference/supported-browsers/) a navegadores com mais de cinco anos ou sem atualização há mais de dois, e a motores modificados ou embutidos. Portanto: TLS e certificados provavelmente não bloqueiam; o mais provável é o desafio JavaScript exigir um motor atual. **Também não está garantido que os ports comunitários passem**, por serem motores modificados. É o primeiro teste da Fase 0.

## 14. O que falta confirmar no aparelho
1. Erro exato do Edge nos dois sites.
2. `AppMemoryUsageLimit` real do 640.
3. Se Venetium e gecko-w10m instalam, abrem os dois sites, passam o desafio e baixam arquivos.
4. Estado atual do interop unlock.
5. Se o build do motor funciona numa VM Windows 11 ARM64 ou exige x64.
6. Raízes presentes no repositório de certificados do aparelho.

## 15. Venetium no Lumia 640 (2026-12-29)

- Pacote `Venetium_150.7871.222.79_ARM.appx`, baixado da página de versões do GitHub; SHA-256 `fc84fa5b00955cb449fd3fb85ed9967b3c93b7e0fcc638bb417446c180630582`, igual ao publicado.
- **Instalado** no RM-1109 (10.0.15063, desbloqueio Interop) com `WinAppDeployCmd` pelo USB. O comando terminou com `0x800705B4` (tempo esgotado) depois de 2 min 38 s, mas a lista de apps do aparelho mostra `Venetium_150.7871.222.79_arm__7p434m16tbgc6`.
- O certificado não precisou ser instalado de novo: o identificador do autor é o mesmo do Megler, já presente no telefone.
- **Relato do usuário em 2026-12-29:** APKPure e APKMirror abriram no aparelho, com a interface original do Venetium. Não há capturas nem tempos medidos.
