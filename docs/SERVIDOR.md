# Servidor de renderização remota: arquitetura e protocolo

Descreve o que o código de `browser-server/` faz hoje, para quem for escrever o cliente do telefone. Instalação e avisos de privacidade estão em [`browser-server/README.md`](../browser-server/README.md). A imagem Docker **ainda não foi construída nem testada**.

## Arquitetura

```
celular  <-- HTTPS / WSS (TLS 1.2+) -->  server.js  <-- DevTools -->  Chromium  --> guard.js --> internet
```

| Arquivo | Papel |
|---|---|
| `src/server.js` | Rotas HTTP, WebSocket, sessões, ociosidade |
| `src/auth.js` | Certificado autoassinado, código de pareamento, tokens |
| `src/browser.js` | Uma sessão (perfil do Chromium) e suas abas |
| `src/frames.js` | Compara quadros e codifica só o que mudou |
| `src/page.js` | Script injetado nas páginas: foco em campos e listas `<select>` |
| `src/guard.js` | Proxy HTTP local por onde o Chromium acessa a rede |
| `src/ads.js` | Lista de domínios de anúncio e rastreio |

O proxy resolve cada nome, recusa o nome se **qualquer** resposta não for um endereço público (ou estiver em uma sub-rede do próprio servidor) e conecta no endereço que verificou, o que impede *DNS rebinding*. Redirecionamentos passam por ele de novo. Portas permitidas: 80, 443, 8080, 8443. O WebRTC sem proxy fica desativado.

Há duas sessões possíveis: **normal** (perfil persistente em `DATA_DIR/profile`) e **privativa** (perfil temporário, apagado na desconexão). Sobras de execuções interrompidas são apagadas quando o servidor inicia. Não use o mesmo `DATA_DIR` em duas instâncias.

## Sandbox do Chromium

O sandbox fica **ligado**. No contêiner:

- o processo roda como usuário sem privilégios (uid 10001), com `cap_drop: ALL` e `no-new-privileges`, então o sandbox *setuid* não funciona e o Chromium usa *user namespaces*;
- o host precisa permitir user namespaces sem privilégio (no Debian, `kernel.unprivileged_userns_clone=1`, que é o padrão atual);
- o seccomp precisa liberar `clone` com flags de namespace, `unshare`, `setns` e `chroot`: é o que `seccomp-chromium.js` acrescenta ao perfil padrão do Docker;
- no Ubuntu 23.10 ou mais novo, o AppArmor pode restringir user namespaces (`kernel.apparmor_restrict_unprivileged_userns`). Se o Chromium falhar só por isso, a correção é um perfil AppArmor para o contêiner. Desligar a proteção no host afeta a máquina inteira: decida com cuidado.

Nada disso foi testado em contêiner ainda. `NO_SANDBOX=1` existe, mas nunca é definido pela imagem nem pelo Compose.

## TLS

Na primeira execução o servidor cria um certificado EC P-256 autoassinado (10 anos) em `DATA_DIR`. O cliente **não** pode validá-lo por autoridade certificadora: ele fixa a impressão digital.

**Impressão digital** = SHA-256 do certificado em DER, em hexadecimal minúsculo, sem `:` (64 caracteres).

## Pareamento

1. No servidor, `node src/pair.js` gera um código de 10 caracteres do alfabeto `ABCDEFGHJKLMNPQRSTUVWXYZ23456789`, mostrado como `XXXXX-XXXXX`. Vale 5 minutos, uma vez, com até 5 provas erradas. Um código novo substitui o anterior.
2. O cliente abre a conexão TLS, calcula a impressão digital do certificado **que está vendo** e envia:

   ```
   POST /pair
   {"proof": "<hex>", "name": "nome do aparelho"}
   ```

   `proof = hex( HMAC-SHA256(chave = código, mensagem = "client:" + impressão) )`. A chave são os 10 caracteres em ASCII, maiúsculos, **sem o hífen**. `name` é opcional (até 40 caracteres; padrão `Lumia`).
3. Resposta `200`:

   ```
   {"token": "<64 hex>", "proof": "<hex>"}
   ```

4. O cliente **deve** conferir `proof == hex( HMAC-SHA256(código, "server:" + impressão) )`. Se não conferir, há alguém no meio: descarte o token.
5. Guarde o token e a impressão. Nas próximas conexões, recuse outro certificado **antes** de enviar o token.

Erros: `403` (sem código ativo, código vencido, esgotado ou prova errada), `400` (corpo inválido), `413` (corpo com mais de 2000 caracteres).

## Autenticação

Toda rota, exceto `POST /pair`, e o upgrade do WebSocket exigem:

```
Authorization: Bearer <token>
```

Sem token válido a resposta é `401`. O token não expira; revoga-se apagando-o de `devices.json`.

## Rotas HTTP

Respostas em JSON, com `cache-control: no-store` (exceto o conteúdo de arquivos). `?private=1` escolhe a sessão privativa nas rotas de arquivo; essas rotas só funcionam enquanto a sessão existe.

| Rota | Entrada | Resposta |
|---|---|---|
| `POST /pair` | ver acima | `200 {token, proof}` |
| `GET /health` | | `200 {"ok":true,"version":"1.0.0"}` |
| `GET /file/{id}` | `Range: bytes=a-` ou `bytes=a-b` (opcional) | `200` ou `206`, `application/octet-stream`, com `Content-Length`, `Accept-Ranges`, `ETag`; `416` se o intervalo for inválido |
| `DELETE /file/{id}` | | `200 {}`; o arquivo é apagado |
| `POST /upload?name=NOME` | corpo = bytes do arquivo | `200 {"id":"<24 hex>"}`; `413` acima de 100 MiB |
| qualquer outra, ou arquivo/sessão inexistente | | `404` |

O `id` de `/file/` vem da mensagem `download`. O nome do arquivo não vem nos cabeçalhos: use o da mensagem. O `id` de `/upload` é usado na mensagem `files`.

## WebSocket

```
GET /ws             sessão normal
GET /ws?private=1   sessão privativa
```

- Mensagens de controle são **texto**, um objeto JSON por mensagem, com o campo `t`. Quadros de tela são **binários**.
- Cliente para servidor: no máximo 1 MiB por mensagem. JSON inválido ou que não seja objeto é ignorado. Sem `permessage-deflate`.
- O servidor envia *ping* a cada 30 s e encerra quem não responder com *pong*.
- Uma conexão nova na mesma sessão derruba a anterior com o código `4000` (`replaced`). Se o Chromium não iniciar, `1011` (`chromium`). Upgrade sem token: `401`.
- A primeira mensagem do servidor é `hello`. Mensagens enviadas antes dela ficam guardadas e são processadas depois.
- `ack`, `dialog`, `stop`, `go` e `files` são executadas na hora; as demais, uma por vez, na ordem de chegada. Como `go` não espera a fila, aguarde `opened` antes de usar uma aba nova.
- Ação que falha não gera resposta (vai só para o log do servidor), salvo os erros de carregamento (`error`).

### Telefone para servidor

`tab` é o número da aba. `x`, `y`, `dx`, `dy` estão nas **unidades lógicas da tela do telefone** (o `w` x `h` enviado em `size`), não em pixels do quadro.

Mensagens sem `tab`:

| `t` | Campos | Efeito |
|---|---|---|
| `size` | `w`, `h`, `scale`, `desktop?`, `ads?` | Tamanho da área de página e densidade. `w` e `h` de 200 a 1400, `scale` de 1 a 3 (fora disso é limitado). `desktop: true` usa largura de 1100 px no site. `ads` (padrão `true`) liga o bloqueio de anúncios, que vale para as duas sessões. Padrão antes de qualquer `size`: 360 x 566, escala 2, móvel. |
| `new` | `ref?` | Cria uma aba. Respostas: `tab` e depois `opened` com o mesmo `ref`. |
| `list` | | Resposta `list`. |
| `clear` | `cookies?`, `cache?` | Apaga cookies e/ou cache. Resposta `cleared`. O cache só é apagado se houver uma aba aberta. |

Mensagens com `tab` (se a aba não existir, a resposta é `closed`):

| `t` | Campos | Efeito |
|---|---|---|
| `show` | | Passa a transmitir esta aba e para as outras. Só a aba mostrada envia quadros. |
| `hide` | | Para de transmitir. |
| `close` | | Fecha a aba. |
| `go` | `url` | Abre uma URL `http` ou `https`. Outros esquemas são recusados. |
| `back`, `forward`, `reload`, `stop` | | Navegação. |
| `tap` | `x`, `y` | Clique com o botão esquerdo. |
| `wheel` | `x`, `y`, `dx`, `dy` | Rolagem a partir do ponto. |
| `zoom` | `value` | Zoom de pinça, de 1 a 4. Volta a 1 a cada navegação. |
| `hold` | `x`, `y` | Toque longo: pergunta o que há no ponto. Resposta `hold`. |
| `text` | `value`, `enter?` | **Substitui** todo o conteúdo do campo focado por `value` (vazio apaga). `enter: true` pressiona Enter em seguida. |
| `choose` | `on` | Lista de índices (a partir de 0) marcados no `<select>` anunciado em `select`. |
| `dialog` | `ok`, `value?` | Responde a um `alert`, `confirm`, `prompt` ou `beforeunload`. `value` é o texto do `prompt`. |
| `files` | `ids` | Entrega ao seletor de arquivos os envios feitos por `/upload`. Lista vazia não anexa nada. |
| `find` | `q`, `back?` | Busca na página. Resposta `found`. |
| `ack` | `seq` | Confirma o quadro desenhado. |

### Servidor para telefone

| `t` | Campos | Quando |
|---|---|---|
| `hello` | `tabs` (números) | Logo após conectar: abas que a sessão já tem. |
| `tab` | `tab`, `opened: true` | Uma aba ficou pronta, pedida por `new` ou aberta pela página (popup). |
| `opened` | `tab`, `ref` | Resposta a `new`. |
| `closed` | `tab` | A aba fechou ou não existe. |
| `list` | `tabs` | Resposta a `list`. |
| `cleared` | | Resposta a `clear`. |
| `state` | `tab`, `url`, `title`, `back`, `forward`, `loading` | Início e fim de navegação e ao mostrar a aba. `back` e `forward` dizem se há histórico. |
| `error` | `tab`, `text` | Falha ao carregar (`ERR_...` ou `timeout`, 45 s) ou `crash`. |
| `check` | `tab` | O site respondeu com um desafio do Cloudflare: a pessoa precisa resolvê-lo tocando na tela. |
| `focus` | `tab`, `kind`, `value`, `label` | Um campo de texto ganhou foco: abra o teclado. `kind` é `rich`, `area` ou o `type` do `input`. `value` vai vazio para senhas; até 4000 caracteres. |
| `blur` | `tab` | O foco saiu do campo. |
| `select` | `tab`, `multiple`, `options: [{text, on, off}]` | A pessoa tocou em um `<select>`: mostre a lista (até 500 itens; `off` = desabilitado) e responda com `choose`. |
| `dialog` | `tab`, `kind`, `text`, `value` | A página abriu um diálogo; ela fica parada até a resposta. |
| `file` | `tab`, `multiple` | A página pediu um arquivo: envie por `/upload` e responda com `files`. |
| `download` | `id`, `name`, `state`, e `from` ou `size` | Sem `tab`. `state: "start"` (com `from`, o host, que pode ser vazio), depois `"ready"` (com `size`; baixe em `/file/{id}`) ou `"failed"`. |
| `hold` | `tab`, `href`, `src`, `text` | Resposta ao toque longo: link, imagem e texto do ponto (vazios se não houver). |
| `found` | `tab`, `ok` | Resposta a `find`. |

`focus`, `blur` e `select` só são enviados para a aba mostrada. Eles partem de um script que roda dentro da página, então **a página pode forjá-los**, assim como controla títulos e textos: trate tudo como conteúdo não confiável.

## Quadros (mensagens binárias)

Inteiros em *little-endian*. O quadro é sempre da aba mostrada.

Cabeçalho (12 bytes):

| Posição | Tipo | Campo |
|---|---|---|
| 0 | u8 | tipo, sempre `1` |
| 1 | u8 | `n`, número de retângulos (0 a 24) |
| 2 | u32 | `seq` |
| 6 | u16 | largura da imagem, em pixels |
| 8 | u16 | altura da imagem, em pixels |
| 10 | i16 | `dy`, deslocamento vertical |

Seguem `n` retângulos, cada um com:

| Posição | Tipo | Campo |
|---|---|---|
| 0 | u16 | `x` |
| 2 | u16 | `y` |
| 4 | u16 | largura |
| 6 | u16 | altura |
| 8 | u32 | `len` |
| 12 | bytes | imagem JPEG com `len` bytes |

Como desenhar, mantendo uma imagem do tamanho anunciado:

1. Se o tamanho mudou, descarte a imagem anterior (o quadro traz a tela inteira).
2. Se `dy > 0`, copie a imagem **para cima** em `dy` linhas (a linha `dy` vai para a linha 0). Se `dy < 0`, copie **para baixo** em `-dy` linhas. As linhas não sobrescritas ficam como estavam.
3. Desenhe os retângulos em ordem.
4. Envie `{"t":"ack","tab":<aba mostrada>,"seq":<seq>}`.

Há no máximo **2 quadros sem confirmação**: sem `ack`, a transmissão para. A qualidade JPEG varia de 40 a 85 conforme o tempo do `ack` (abaixo de 140 ms sobe, acima de 350 ms desce); com 80 ou mais não há subamostragem de cor. `seq` recomeça em 1 quando o codificador é reiniciado (navegação, mudança de tamanho, zoom ou `show`), portanto não o trate como sempre crescente. A tela não informa a que aba pertence: ao trocar de aba, o primeiro quadro após o `state` da nova aba traz a tela inteira, e quadros atrasados da anterior podem ser desenhados antes dele.

## Sessões e tempo de vida

- Desconectar a sessão normal mantém as abas; após `IDLE_MINUTES` sem cliente o navegador é encerrado (cookies e perfil permanecem). Ao reconectar, use as abas de `hello` e envie `size` e `show`.
- Desconectar a sessão privativa encerra o navegador e apaga o perfil e os arquivos.
- Os arquivos baixados e enviados somem quando o navegador é encerrado.

## Exemplo de sequência

```
<- {"t":"hello","tabs":[]}
-> {"t":"size","w":360,"h":566,"scale":2}
-> {"t":"new","ref":1}
<- {"t":"tab","tab":1,"opened":true}
<- {"t":"opened","tab":1,"ref":1}
-> {"t":"show","tab":1}
-> {"t":"go","tab":1,"url":"https://example.com/"}
<- {"t":"state","tab":1,...,"loading":true}
<- (binário)
-> {"t":"ack","tab":1,"seq":1}
<- {"t":"state","tab":1,...,"loading":false}
```

`test/phone.js` é um cliente de referência em Node que desenha os quadros e responde com `ack`.
