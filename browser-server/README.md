# MeuLab Browser Server

Servidor **opcional** de renderização remota do MeuLab Browser. Um Chromium comum, com janela (em um display virtual no contêiner), roda na sua máquina e envia ao celular, por HTTPS e WebSocket, só os pedaços da tela que mudaram. O celular devolve toques, rolagem e texto.

O aplicativo do telefone ainda **não** tem o cliente desse modo. O protocolo completo está em [`docs/SERVIDOR.md`](../docs/SERVIDOR.md), para quem quiser escrever um.

> **A imagem Docker ainda não foi construída nem executada.** O `Dockerfile`, o `compose.yaml` e o passo do seccomp foram escritos e revisados, mas não testados. Os testes automatizados rodam fora de contêiner e sem Chromium.

## O que o servidor enxerga

**Tudo.** As páginas são abertas no servidor: ele vê os endereços, o conteúdo, os cookies, os arquivos baixados e enviados e **cada senha que você digitar no celular**. Quem administra a máquina, ou quem conseguir ler o volume de dados, tem acesso às sessões em que você está conectado. Use só em um servidor seu. Não ofereça como serviço a outras pessoas: todos os celulares pareados compartilham o mesmo perfil, os mesmos cookies e a mesma sessão (quem conecta derruba o anterior).

## Nunca exponha à internet

Sem redirecionamento de porta no roteador e sem proxy reverso público. Para usar fora de casa, chegue até o host por uma VPN (Tailscale ou WireGuard). Um cliente no Windows 10 Mobile pode não ter como rodar a VPN; nesse caso, use só na sua rede.

## Instalação com Docker

Requisitos: Docker com Compose, host Linux amd64 ou arm64 (ou Docker Desktop).

1. Gere o perfil seccomp. O sandbox do Chromium precisa criar *user namespaces*, o que o perfil padrão do Docker não permite a um contêiner sem privilégios:

   ```sh
   cd browser-server
   curl -fsSLo moby-default.json https://raw.githubusercontent.com/moby/moby/v27.5.1/profiles/seccomp/default.json
   docker run --rm -v "$PWD:/w:ro" node:22.20.0-bookworm-slim node /w/seccomp-chromium.js /w/moby-default.json > seccomp-chromium.json
   ```

   Se você já tem Node no host: `node seccomp-chromium.js moby-default.json > seccomp-chromium.json`.

2. Suba o servidor:

   ```sh
   docker compose up -d --build
   docker compose logs -f
   ```

3. Por padrão a porta só atende em `127.0.0.1`. Para um celular na mesma rede, crie um arquivo `.env` com o endereço do host nessa rede (ou na VPN):

   ```sh
   BIND_ADDRESS=ENDERECO_DO_HOST
   ```

Se o celular conectar e receber o fechamento `1011 chromium`, o navegador não iniciou. Veja os logs e [o que o sandbox exige](../docs/SERVIDOR.md#sandbox-do-chromium). O servidor **não** desliga o sandbox sozinho.

## Instalação sem Docker

Node 20 ou mais novo, `openssl` e o Google Chrome instalado (ou outro Chromium, apontado por `CHROMIUM`). Em Linux sem ambiente gráfico, rode dentro do `xvfb-run`.

```sh
cd browser-server
npm ci --omit=dev
npm start
```

## Pareamento

Com o servidor no ar:

```sh
docker compose exec browser node src/pair.js    # sem Docker: npm run pair
```

Sai um código de 10 caracteres, válido por 5 minutos, para um único uso e com no máximo 5 tentativas erradas. Digite-o no cliente. O código não trafega: cada lado prova que o conhece sobre a impressão digital do certificado que está vendo, e o celular recebe um token. O servidor guarda só o hash do token.

Para revogar um aparelho, apague a entrada dele em `devices.json`, no diretório de dados, e reinicie o servidor (uma conexão já aberta não cai sozinha). Para revogar todos, apague o arquivo.

## Variáveis de ambiente

| Variável | Padrão no código | Na imagem | Para que serve |
|---|---|---|---|
| `PORT` | `8640` | `8640` | Porta HTTPS. O `compose.yaml` e o `EXPOSE` supõem 8640. |
| `HOST` | `0.0.0.0` | (padrão) | Endereço de escuta. Sem Docker, restrinja ao endereço que o celular usa. |
| `DATA_DIR` | `browser-server/data` | `/data` | Certificado e chave, aparelhos pareados, perfil do navegador, downloads. |
| `IDLE_MINUTES` | `10` | (padrão) | Minutos sem celular conectado até o navegador ser encerrado. |
| `CHROMIUM` | vazio (usa o Google Chrome instalado) | `/usr/lib/chromium/chromium` | Caminho do executável do Chromium. |
| `CHROMIUM_ARGS` | vazio | (vazio) | Argumentos extras, separados por espaço. Podem enfraquecer a proteção: use com cuidado. |
| `NO_SANDBOX` | vazio (sandbox ligado) | (vazio) | `1` desliga o sandbox do Chromium. Não recomendado: uma falha no navegador passa a dar acesso ao processo do servidor. |

`DISPLAY` (`:99` na imagem) é do X, não do servidor. `BIND_ADDRESS` e `SECCOMP_PROFILE` são só do `compose.yaml`.

## Limites conhecidos

- O proxy de saída só permite endereços públicos, nas portas 80, 443, 8080 e 8443. Páginas da sua rede local **não** abrem, de propósito.
- O filtro de sub-redes locais usa as interfaces que o servidor enxerga. Dentro do Docker ele não vê as da sua casa: se os seus aparelhos têm endereço IPv6 público (ou IPv4 público) e o contêiner ganhar acesso por essa rota, uma página pode alcançá-los. A rede bridge padrão do Compose não tem IPv6. O próprio endereço público do seu roteador também não é reconhecido como local.
- O código de pareamento tem cerca de 50 bits. Pareie em uma rede de confiança: um atacante no meio do caminho, com muito poder de cálculo, poderia tentar quebrá-lo dentro dos 5 minutos. Quem está na rede também pode gastar as 5 tentativas de um código.
- Cada envio de arquivo tem no máximo 100 MiB. Não há cota total: downloads e envios ocupam o volume de dados até o navegador ser encerrado.
- Há no máximo uma sessão normal e uma privativa. A privativa é apagada quando o celular desconecta.
- A lista de bloqueio de anúncios é curta.
- Não há áudio nem vídeo fluido: o modo é para ler e navegar.
- O Chromium é automatizado (via DevTools) e não esconde isso. No modo "site móvel" ele pede o layout de celular com um identificador de Chrome para Android. Alguns sites podem recusar o acesso ou pedir verificação humana, que é sempre feita por você.

## Testes

```sh
npm ci && npm test
```

## English summary

Optional remote rendering backend for MeuLab Browser: a headful Chromium on your own machine, streaming changed screen regions to a paired phone over HTTPS and WebSocket, with an outbound proxy that refuses private addresses. **The server sees all traffic, including every password you type.** Never expose it to the internet; use a VPN. Deploy with Docker Compose after generating the seccomp profile (above). The Docker image has not been built or run yet, and there is no phone client yet. Wire protocol: [`docs/SERVIDOR.md`](../docs/SERVIDOR.md) (Portuguese).
