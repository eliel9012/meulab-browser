# Medidas no aparelho

Lumia 640 (RM-1109), Windows 10 Mobile 10.0.15063, 1 GB de memória. Navegador 0.2.1, uma sessão em 29/12/2026, lida do registro do app.

| O que foi medido | Valor | Meta |
|---|---|---|
| Interface na tela | 0,3 s de registro | menos de 3 s |
| Motor pronto para abrir uma página | 3,5 s de registro | menos de 3 s |
| Primeiro quadro do motor | 6,1 s desde a abertura | sem meta |
| Memória com a UOL aberta, aos 36 s | 201 MB | 390 MB é o limite do sistema |
| Maior memória registrada, aos 40 s | 266 MB; o motor recebeu aviso de pouca memória e liberou parte | 390 MB |

O relógio do registro começa um pouco depois da abertura do app: some cerca de 0,4 s aos dois primeiros valores.

## O que ainda não foi medido

- **Tempo até a página terminar.** A 0.2.1 anotava a chegada antes da hora. O código já foi corrigido e vale a partir da 0.2.2.
- **Quadros por segundo ao rolar.** As duas leituras do registro deram 0, com a tela possivelmente parada.
- **Memória com o navegador parado na página inicial.**

## Sites

| Site | Nesta interface | Observação |
|---|---|---|
| UOL | abriu | relato do usuário |
| APKMirror, APKPure | falta testar | abriram na interface original do Venetium |
| Google, Bing, DuckDuckGo, Wikipedia, GitHub, YouTube, Reddit, Microsoft, Archive.org, Hacker News, adsb.meulab.fun | falta testar | |
