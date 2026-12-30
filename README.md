# MeuLab Browser

Um navegador com o motor do Chromium 150 e cara de Windows Phone, para celulares com **Windows 10 Mobile** (build 15063 ou mais nova, ARM de 32 bits). Feito para o Lumia 640, de 1 GB. Interface em português e inglês.

O navegador que veio no telefone parou em 2017 e já não abre muitos sites. Aqui a página é desenhada pelo [Venetium](https://github.com/Computershik73/venetium-w10m), um Chromium portado para esses aparelhos por Computershik73. Este projeto acrescenta a interface e as funções em volta dele.

*In short: a Metro-style browser for Windows 10 Mobile (ARM32), built over the [Venetium](https://github.com/Computershik73/venetium-w10m) engine (Chromium 150). In development; see the status table below. The interface is in Portuguese and English.*

## Situação

**Versão 0.2.1, em desenvolvimento.** Compilou e foi instalada no Lumia 640 (RM-1109, 15063). A primeira página aberta nesta interface foi a UOL, em 29/12/2026. Os números estão em [docs/MEDIDAS.md](docs/MEDIDAS.md).

| Função | Escrita e compilada | Testada no PC ou Mac | Testada no Lumia |
|---|---|---|---|
| Motor Chromium 150, com a interface original do Venetium | não se aplica | não roda no PC | sim: APKPure e APKMirror abriram |
| O mesmo motor nesta interface | sim | não roda no PC | sim: a UOL abriu |
| Barra inferior, endereço e busca em um campo só | sim | lógica de endereços | não |
| Abas, reabrir fechada, continuar de onde parou | sim | lógica das listas | não |
| Página inicial em blocos, favoritos em pastas, histórico | sim | lógica das listas | não |
| Sessão privada, com perfil descartável | sim | não | não |
| Modo leitura, aliviar página pesada, ocultar anúncios | sim | sim, no Chrome do Mac | não |
| Downloads para uma pasta escolhida | sim | não | não |
| Buscar na página, versão para computador, compartilhar | sim | não | não |
| Avisos e permissões das páginas, envio de arquivos | sim | não | não |
| Diagnóstico | sim | não | não |
| Servidor remoto opcional (`browser-server/`) | sim | sim, no Mac; a imagem Docker nunca foi montada | não se aplica |
| Modo remoto no app | sim | mensagens e endereços | não |

**Limites conhecidos:**
- **Ocultar anúncios** só os tira da tela. Eles ainda são baixados e podem rastrear, porque o motor não deixa barrar pedidos.
- **A sessão privada** fecha e reabre o navegador: o motor aceita um perfil por vez.
- **O modo remoto** entrega ao seu servidor tudo o que você abre e digita, inclusive senhas. O app pergunta antes.

**Ainda não existe:** miniaturas das abas, barra que some ao rolar e pacote pronto para baixar.

As medidas são de uma sessão só, com uma página. Faltam os outros sites, os quadros por segundo e o tempo até a página terminar.

## Instalar

Ainda não há pacote pronto para baixar. Para compilar o seu:

1. **No telefone:** modo de desenvolvedor e *interop unlock*, que libera a compilação de JavaScript para código nativo. O caminho está em [Android no Lumia](https://github.com/eliel9012/android-no-lumia#passo-a-passo), passos 1 a 3.
2. **No PC:** Visual Studio 2017 com a carga da Plataforma Universal do Windows e o SDK 10.0.15063.
3. **O motor:** baixe `Venetium_150.7871.222.79_ARM.appx` na [página do autor](https://github.com/Computershik73/venetium-w10m/releases/tag/v150.7871.222.79) e extraia em `engine/`. Os arquivos que ficam de fora e o SHA-256 esperado estão em `scripts/fetch-engine.sh`.
4. **O certificado:** crie o seu em `signing/MeuLab_Dev.pfx`. O `scripts/vm-cert.ps1` faz isso para a máquina de compilação do projeto.
5. Abra `src/Navegador/Navegador.csproj`, escolha **Release** e **ARM** e gere o pacote.
6. Instale com o telefone no USB:

```bat
WinAppDeployCmd install -file Navegador_0.2.1.0_ARM.appx -ip 127.0.0.1
```

O comando pode terminar com `0x800705B4`, que é só tempo esgotado: o pacote tem 122 MB. Confira com `WinAppDeployCmd list -ip 127.0.0.1`.

Os scripts `vm-*.sh` e `fetch-engine.sh` automatizam tudo isso para quem usa Mac com uma VM do Parallels chamada "Windows 11".

## Pastas

| Pasta | Conteúdo |
|---|---|
| `src/Navegador/Engine` | Ponte em C# com o motor: abas, toque, teclado, eventos |
| `src/Navegador/Core` | Endereços, histórico, favoritos, preferências e registro |
| `src/Navegador/*.xaml.cs` | Interface |
| `src/Navegador/Remote` | Modo remoto: conexão, pareamento e tela |
| `browser-server` | [Servidor remoto opcional](browser-server/README.md), em Node.js. Protocolo em [docs/SERVIDOR.md](docs/SERVIDOR.md) |
| `docs/VIABILIDADE.md` | O estudo que levou a este motor, com os caminhos descartados |
| `tests`, `scripts`, `tools` | Testes, compilação e cópia de arquivos pelo USB |

## Privacidade e segurança

- **Certificados HTTPS** são sempre validados. O app não tem opção para ignorar erros.
- **O registro técnico** fica no telefone e tem os endereços removidos. Nada é enviado.
- **Verificações humanas**, como a caixa do Cloudflare, são tocadas pelo usuário. O app não as contorna.
- **Limite importante:** o Windows 10 Mobile não recebe mais correções da Microsoft, e o motor só é atualizado quando o Venetium publica versão nova. Evite usar o aparelho para banco e outras contas sensíveis.

## Créditos e licença

GPL 3 (veja [LICENSE](LICENSE)). O motor é o [Venetium para Windows 10 Mobile](https://github.com/Computershik73/venetium-w10m), também GPL 3, e não é redistribuído neste repositório. Chromium é um projeto do Google e colaboradores.

Lumia e Windows são marcas da Microsoft. Projeto independente, sem ligação com ela.
