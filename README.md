# Fiber Plugin - AutoCAD para Projetos de Fibra Óptica

Plugin para AutoCAD que auxilia em projetos de redes de fibra óptica (FTTH/FTTx): lançamento de cabos,
postes, CTO/CEO, cálculo de esforços, relatório em Excel e pranchas para PDF.
Compatível com **AutoCAD 2022, 2023, 2024, 2025 e 2026** (inclusive verticais como Map 3D e Civil 3D).

## Tecnologias
- Linguagem: C#
- Duas compilações do mesmo código:
  - `net48` (.NET Framework 4.8, pacote `AutoCAD.NET` 24.1) → AutoCAD 2022, 2023 e 2024
  - `net8.0-windows` (.NET 8, pacote `AutoCAD.NET` 25.1.0) → AutoCAD 2025 e 2026
- [Clipper2](https://github.com/AngusJohnson/Clipper2) (licença Boost) para unir e recortar o contorno das ruas

## Instalação

### Instalador pronto (recomendado)
O instalador da versão atual fica em [`Instalador/FiberPlugin-1.9.111.msi`](Instalador/FiberPlugin-1.9.111.msi).
Baixe, feche o AutoCAD e execute; não precisa compilar nada. Ao abrir o AutoCAD aparece a aba **Fibra**
e a mensagem *"Fiber Plugin v&lt;versão&gt; carregado"* na linha de comando.

Para desinstalar, use Configurações > Aplicativos > "Fiber Plugin para AutoCAD".

### Verificar o computador
Clique duas vezes em [`Verificacao/Verificar.bat`](Verificacao/Verificar.bat). Ele confere Windows 64 bits,
AutoCAD 2022–2026, .NET Framework 4.8, .NET 8 Desktop Runtime e se o plugin está instalado e atualizado.
Para o que faltar, pergunta se quer instalar (pelo winget ou pelo `.msi` da pasta `Instalador`).
Opcionalmente confere também as ferramentas para compilar (.NET SDK 8 e Git).

### Primeiro uso num PC novo
1. Rode `Verificacao/Verificar.bat` (ou instale o `.msi` da pasta `Instalador`).
2. No AutoCAD, abra **Configuração > Configuração de Projeto** (aba Fibra), clique em **Atualizar Blocos** e escolha o `FiberPlugin/Blocos/BLOCOS.dwg` do projeto.
3. Em cada desenho, defina a **Zona UTM** e a **Escala** (em **Configuração de Projeto**) e os **Parâmetros** de cálculo.

### Gerar um instalador novo
1. Altere `<Version>` em `FiberPlugin/FiberPlugin.csproj`.
2. Rode:
   ```bash
   powershell -ExecutionPolicy Bypass -File Instalacao/build.ps1
   ```
3. O `.msi` novo sai direto na pasta `Instalador`, no lugar do anterior: fica só a versão atual.
   Instalado por cima, ele substitui a versão antiga sem precisar desinstalar.

### Como funciona
O plugin é instalado como pacote do **Autoloader** do AutoCAD em
`C:\Program Files\Autodesk\ApplicationPlugins\FiberPlugin.bundle`:

```
FiberPlugin.bundle/
├── PackageContents.xml     diz ao AutoCAD qual DLL carregar em cada versão
└── Contents/
    ├── net48/FiberPlugin.dll   AutoCAD 2022-2024 (+ Clipper2Lib.dll)
    ├── net8/FiberPlugin.dll    AutoCAD 2025-2026 (+ Clipper2Lib.dll)
    ├── Dados/  Blocos/         conteúdo padrão
    ├── Normas/                 NDU 009 da Energisa em PDF (botão Norma NDU 009)
    └── README.md               este arquivo
```

- **Carrega sozinho** ao abrir o AutoCAD, sem `NETLOAD`.
- **Sem aviso de segurança (SECURELOAD):** `Program Files\Autodesk\ApplicationPlugins` é pasta
  confiável do AutoCAD.
- **Sem planilhas**: cabos, postes, tabela de tração e dados da empresa vêm com o plugin e são editados no botão
  **Configuração** (Configuração de Desenho; a empresa, na de Projeto). O que você muda fica em `Documentos\Fiber Plugin` (sem precisar de administrador); atualizar ou
  desinstalar o plugin não apaga nada dessa pasta. As planilhas das versões até a 1.9.35 (`Dados\cabos.csv`,
  `postes.csv`, `tracao_ndu009.csv` e `empresa.txt`) são convertidas sozinhas na primeira abertura e guardadas em
  `Dados\Antigos`.
- **Os blocos vêm de um único `BLOCOS.dwg`**: o escolhido no **Atualizar Blocos** (Configuração de Projeto; ex.: o da pasta
  do projeto) ou, sem ele, a cópia que vem no pacote. Com o arquivo escolhido, um bloco novo aparece só
  de salvar o `BLOCOS.dwg`, sem reinstalar.

### Assinatura digital (opcional)
Só é necessária para carregar a DLL de fora das pastas confiáveis ou para distribuir a terceiros.
Com um certificado de assinatura de código instalado no Windows:
```bash
powershell -ExecutionPolicy Bypass -File Instalacao/build.ps1 -Certificado <thumbprint>
```
Para testes internos, `Instalacao/criar-certificado-teste.ps1` gera um certificado autoassinado.

## Desenvolvimento

```bash
cd FiberPlugin
dotnet build
```

No AutoCAD, rode `NETLOAD` e escolha a DLL da versão certa:
- AutoCAD 2022-2024: `FiberPlugin\bin\Debug\net48\FiberPlugin.dll`
- AutoCAD 2025-2026: `FiberPlugin\bin\Debug\net8.0-windows\FiberPlugin.dll`

Carregado por `NETLOAD`, o plugin usa diretamente as pastas `FiberPlugin/Dados` (figuras do memorial),
`FiberPlugin/Blocos` e `FiberPlugin/Normas` do código-fonte. Se a versão instalada também estiver ativa, desinstale-a antes de testar para não
carregar duas cópias.

As animações das dicas dos botões (`FiberPlugin/Dados/Animacoes/<COMANDO>.mp4`) são desenhadas por código no
projeto `Instalacao/Animacoes` (cenas em `Scenes.cs`). Depois de mudar uma cena, gere os vídeos de novo:

```bash
cd Instalacao/Animacoes
dotnet build -c Release
dotnet bin/Release/net8.0-windows10.0.19041.0/Animacoes.dll
```

Opções: `--only FIBRA_LANCAR_CABO` gera um só; `--sheets <pasta>` grava também 8 quadros de cada vídeo num PNG,
para conferir sem abrir o vídeo. O passo a passo que aparece embaixo do vídeo fica em `FiberPlugin/UI/ToolHelp.cs`.

## Estrutura de pastas

```
AutoCad_BD/
├── FiberPlugin/            código do plugin
│   ├── Commands/           comandos do AutoCAD
│   ├── Core/               rotinas compartilhadas (cálculos, desenho, biblioteca de blocos)
│   ├── Models/             catálogo de cabos
│   ├── UI/                 aba Fibra, menu e janelas
│   ├── Dados/
│   │   ├── Memorial/       logo.png e figuras de instalação do memorial
│   │   └── Animacoes/      vídeos das dicas dos botões (um .mp4 por comando)
│   ├── Blocos/
│   │   └── BLOCOS.dwg      todos os blocos do plugin (a única biblioteca)
│   └── Normas/
│       └── NDU 009 - ....pdf   a norma da Energisa (versão 8.1), aberta pelo botão Norma NDU 009
├── Instalacao/             como gerar o instalador
│   ├── build.ps1           compila e gera o .msi em Instalador/
│   ├── PackageContents.xml manifesto do Autoloader do AutoCAD
│   ├── Installer/          projeto WiX do .msi (e texto da tela de instalação)
│   ├── Animacoes/          gerador dos vídeos das dicas (não vai no instalador)
│   └── criar-certificado-teste.ps1   opcional, para assinar as DLLs
├── Instalador/
│   └── FiberPlugin-<versão>.msi      instalador da versão atual (só um)
└── Verificacao/
    ├── Verificar.bat       clique duas vezes para conferir o computador
    └── verificar.ps1
```

**Dados**: cabos, postes, tabela de tração e empresa têm o padrão no código (`CableProvider.Defaults`,
`PoleModels.Defaults`, `TractionTable.Default`) e são editados na **Configuração de Desenho**, que grava em
`Documentos\Fiber Plugin` (`cabos.txt`, `postes.txt`, `tracao.txt`, `empresa.txt` e `configuracoes.txt`). Os
comandos releem esses arquivos a cada uso.

**Blocos**: o plugin usa **somente** os blocos do `BLOCOS.dwg`. Para acrescentar, alterar ou remover um
bloco, edite esse arquivo, salve e clique em **Atualizar Blocos** (em Configuração de Projeto). Ao inserir, a definição é copiada do
`BLOCOS.dwg` automaticamente, sem template; se o desenho já tiver um bloco com o mesmo nome, ele é
substituído pela versão do `BLOCOS.dwg`. O grupo de cada bloco vem do nome e define o comando que o insere:
POSTE/DT/CC → Postes, CTO → CTO, CEO → CEO, TRAFO/CHAVE/PARA-RAIO/ATERRAMENTO → Elétricos,
AMARRAÇÃO → Amarração. Bloco com outro nome não entra em nenhum comando de inserir.
Um `BLOCOS.bak` que apareça na pasta é o backup automático do AutoCAD ao salvar: pode apagar.

Regras dos blocos:
- **Postes DT e CC**: o Inserir Postes usa um bloco para cada tipo, achado pelo nome nesta ordem:
  exatamente `DT`/`CC`; nome com DT ou CC como palavra (ex.: `POSTE DT`); `DUPLO T`/`CIRCULAR`.
- **Número**: atributo `NUMERO` (ou `NÚMERO`/`ID`), preenchido com P-01, CTO-01... (prefixos da
  Configuração de Desenho, aba Nomes) e usado pelo Renumerar.
- **Tipo do poste**: atributo `NOME` (ou `TIPO`/`INFO`/`DESCRICAO`), preenchido com a altura/esforço (11/300).
- **Coordenadas**: atributos `COORDENADA_X`, `COORDENADA_Y` e `ZONA` são preenchidos na inserção
  (postes e elétricos).
- **Seta de esforço**: se o `BLOCOS.dwg` tiver o bloco `SETA DE ESFORÇO`, ele é usado, com os atributos
  `ESFORCO_KFG` (valor) e `ANGULO` (ou `336`); sem ele, o plugin desenha a seta. Os textos saem no formato do
  modelo de projeto: `24.98 KGF` (esforço a 20 cm do topo) e `ANG. 12°` (direção da resultante).

## Comandos

Todos ficam na aba **Fibra** da faixa de opções e no menu `FIBRA`.

**Dica animada**: nos comandos de Cabos, Inserir, Editar e Esforços, deixe o mouse parado em cima do botão. Primeiro
aparece a dica curta (o que faz e o atalho); mais um instante e ela cresce com uma animação curta do comando sendo
usado e o passo a passo. O tempo até a dica crescer é o do AutoCAD (Opções → Exibir → Dicas de ferramenta).

### Cabos
| Botão | Comando | Função |
|---|---|---|
| Lançar Cabo | `FIBRA_LANCAR_CABO` | Desenha o cabo clicando nos pontos, como o comando LINE: cada trecho aparece na tela ao clicar, **D** desfaz o último ponto e Enter finaliza. Escreve nome e metragem vão a vão. Na aba Fibra é um botão dividido: o clique lança cabo, e a setinha abre a lista com Lançar Cabo e Lançar Backbone. |
| Lançar Backbone | `FIBRA_LANCAR_BACKBONE` | Cabo tronco: lançado como o Lançar Cabo (escolha o cabo na lista e clique nos postes), na layer `FIBRA_BACKBONE_<cabo>` (azul por padrão: a cor fica em Configuração de Desenho > Desenho; o tipo de linha e a espessura são os do cabo) e com a linha bem mais grossa (0,6 mm no papel em 1:1000, que aparece na tela e na impressão). No esforço, relatório, memorial, produção, amarração e Trocar Cabo ele conta como os outros cabos (o Trocar Cabo mantém o backbone). |
| Roteamento Automático | `FIBRA_ROTEAMENTO_AUTO` | Seleciona blocos e gera a rota mais curta entre eles (vizinho mais próximo testando todos os inícios + otimização 2-opt), afastada 1,8 m dos postes. Antes da seleção, pergunta de que lado o cabo passa (`Cima`, `Baixo`, `Esquerda` ou `Direita`; a última escolha fica como padrão enquanto o AutoCAD estiver aberto) e mantém o cabo desse lado na rota inteira, sem trocar de lado nas curvas. No poste DT o cabo vai na face do poste que fica desse lado (segue a rotação do bloco); se o DT estiver girado com as faces na direção do cabo, ele é tratado como poste redondo e o comando avisa. |
| Reserva Técnica | `FIBRA_RESERVA_TECNICA` | Pede a metragem (padrão 30 m; a última usada fica como padrão), o ponto da reserva (poste ou cabo) e o lado do texto, mostrando a seta enquanto o mouse anda. Desenha a seta vermelha apontando para o ponto, com **RESERVA TÉCNICA 30m** ao longo dela, na layer `FIBRA_RESERVA_TECNICA`. Clicando num poste, a seta aponta para o centro dele com a ponta encostada no desenho do poste. Repete para a próxima reserva até o Enter. |
| Cordoalha | `FIBRA_CORDOALHA` | Desenha a cordoalha clicando nos pontos, como o Lançar Cabo: linha laranja tracejada e grossa (largura de 0,5 mm no papel, que aparece na tela e na impressão; layer `FIBRA_CORDOALHA`) com a metragem de cada trecho em verde ("36.97", layer `FIBRA_CORDOALHA_TEXTO`). Não é cabo de fibra: não entra no esforço nem na metragem de cabos do relatório; aparece na Produção do Dia. |

### Inserir
| Botão | Comando | Função |
|---|---|---|
| Postes | `FIBRA_INSERIR_POSTE` | Escolhe o modelo na lista, em ordem de altura e esforço (29 que vêm com o plugin: DT 9/200 a 13/1500 e CC 11/300 a 13/1500, ou os da aba Postes da Configuração de Desenho) e insere o bloco DT ou CC já numerado (P-01, P-02...), com texto de número, altura/esforço e coordenada UTM. Desenho novo, ainda sem zona UTM, recebe a do projeto (a que aparece em Configuração de Projeto, do último projeto; ou a da geolocalização do DWG; sem nenhuma, pergunta), e os postes que já estavam no desenho ganham a linha da zona (ex.: 20 L) no texto. O poste **DT** gira acompanhando o mouse depois do clique (clique para fixar, digite o ângulo ou Enter = 0°); o CC não gira. **M** troca o modelo e **N** o número durante a inserção. |
| CTO | `FIBRA_INSERIR_CTO` | Insere CTO numerada (CTO-01, CTO-02...), vinculada ao poste mais próximo, sem coordenadas. O símbolo sai com **7 mm no papel** no maior lado (7 m em 1:1000; acompanha a Escala), centrado no clique, e o nome fica centralizado logo abaixo. |
| CEO | `FIBRA_INSERIR_CEO` | Igual à CTO, para CEO (blocos `CEO_1`, `CEO_2`: **M** troca o modelo). |
| Splitter | `FIBRA_SPLITTER` | Clique na CTO/CEO e digite o nível do splitter (1º, 2º ou 3º) e a razão (1:2 a 1:64): ele fica gravado na caixa e aparece no texto dela, embaixo do nome. Uma caixa pode ter um de cada nível; marcar o mesmo nível de novo troca a razão. **Remover** tira os splitters da caixa. **Texto** escolhe como o splitter aparece: **Curto** `S1 1:8` (padrão), **Aviso** `SPLITTER DE 1º NÍVEL`, **Ambos** `SPLITTER DE 1º NÍVEL 1:8` ou **Razao** só `1:8`; a escolha vale para todos os desenhos (fica em `configuracoes.txt`) e as caixas com splitter do desenho aberto já são reescritas (as dos outros desenhos mudam quando forem mexidas, ou rodando o Texto neles). O Gerar Relatório conta os splitters por nível e razão (Resumo) e lista os de cada caixa (aba CTO e CEO). |
| Elétricos | `FIBRA_INSERIR_ELETRICOS` | TRAFO, TRAFO COM CHAVE FU, CHAVE FU, CHAVE CH, PARA-RAIO, ATERRAMENTO. |
| Amarração | `FIBRA_INSERIR_AMARRACAO` | Selecione os postes (um, vários ou uma janela; também dá para selecionar antes): cada poste recebe uma amarração em cada direção de cabo que sai dele, sobre a linha do cabo, com a parte redonda logo depois da borda do poste e a parte aberta apontando para o cabo. Passagem = uma de cada lado, derivação com 3 linhas = uma em cada linha, fim de rede = só uma. Rodar de novo troca as amarrações que já estavam em volta do poste. Os cabos são os vértices a até 2,5 m do poste (como no cálculo de esforço). **Enter** sem selecionar insere uma à mão: ponto e direção com o mouse. Sem coordenadas. |

### Esforços
Na aba Fibra os três cálculos ficam num botão só, como o Lançar: o clique roda o **Esforço no Percurso** e a setinha abre o
Esforço no Poste e o Esforço Existente. **Parâmetros de Cálculo** é um botão próprio, ao lado.

| Botão | Comando | Função |
|---|---|---|
| Esforço no Poste | `FIBRA_ESFORCO_TOTAL` | Esforço resultante de todos os cabos no poste clicado, comparado com o nominal. A seta só vai se o poste precisar dela (veja abaixo). |
| Esforço no Percurso | `FIBRA_ESFORCO_PERCURSO` | Calcula o esforço em todos os postes do percurso dos cabos selecionados (total no poste ou só o cabo) e põe a seta só onde a NDU 009 pede: **fim de rede** e **ângulo acima de 10°**. Nos postes de passagem o esforço sai só na linha de comando, e a seta de um cálculo anterior é apagada. Na **derivação** (um cabo termina no poste e outro passa) também vai seta. Cada ponto é vinculado ao poste mais próximo (até 10 m); cabo que termina ou faz ângulo sem poste perto ganha o aviso **SEM POSTE** (não imprime) no lugar da seta. |
| Parâmetros de Cálculo | `FIBRA_PARAMETROS` | Abre uma janela com a altura de fixação do cabo no poste (NDU 009: 5,20 a 5,70 m; padrão 5,40), a tração pela **Tabela 08** da norma ou pelo **peso do cabo**, e a altura mínima do cabo ao solo, com atalhos da Tabela 02 (ruas 5,0 m, rural com veículos 4,5 m, só pedestres 3,0 m). Avisa valor fora da norma; **Padrão da norma** volta aos valores padrão. Gravados no DWG. |
| Esforço Existente | `FIBRA_ESFORCO_EXISTENTE` | Esforço que já existe nos postes selecionados (redes da Energisa e outras ocupantes), em kgf a 20 cm do topo; é somado ao do projeto na comparação com o nominal. |

### Editar

Numeração, troca de cabo e de poste e tamanho do que já está desenhado (na aba Fibra, o painel ao lado de Esforços). Numerar Auto e Numerar Clicando ficam num botão só, como o Lançar: o clique roda o **Numerar Auto** e a setinha abre o Numerar Clicando.

| Botão | Comando | Função |
|---|---|---|
| Renumerar | `FIBRA_RENUMERAR` | Corrige a numeração: clique nos blocos na ordem desejada. No primeiro de cada tipo você digita o número; os seguintes recebem o próximo automaticamente. Funciona em postes, CTO, CEO e qualquer bloco com atributo NÚMERO/ID; atualiza atributo, texto de identificação (sem mudar de lugar) e dados do relatório. **N** define o próximo número; avisa se o número já existir em outro bloco. |
| Trocar Cabo | `FIBRA_TROCAR_CABO` | Troca o tipo de um cabo já lançado sem desenhar de novo (ex.: lançou 06F.O e era 12F.O): escolha o cabo novo na lista e clique nos cabos a trocar, um por vez (Enter termina; cabos já selecionados antes do comando são trocados direto). O percurso fica; a linha vai para a layer do cabo novo e os textos dele (nome e metragens dos vãos) vão junto, com o nome trocado. São os textos da layer do cabo antigo mais perto deste cabo que de qualquer outro, então dois cabos do mesmo tipo lado a lado não trocam os textos um do outro. Avisa se a tração do cabo novo é outra (rode o Esforço no Percurso de novo) e se algum vão passa do vão do cabo novo. |
| Trocar Poste | `FIBRA_TROCAR_POSTE` | Troca o modelo de um poste já inserido sem inserir de novo (ex.: lançou DT 9/200 e era DT 11/300, ou DT por CC): escolha o modelo na lista e clique nos postes, um por vez (Enter termina; postes já selecionados antes do comando são trocados direto). O poste fica no mesmo lugar e continua o mesmo objeto, então setas de esforço, CTO/CEO e o texto continuam ligados a ele; mudam o desenho do bloco (DT ↔ CC), os atributos e o texto ("9/200" → "11/300"). Número, esforço existente e ID da Energisa ficam. Se a altura mudar, avisa para rodar o Esforço no Percurso de novo (a seta mostra o esforço a 20 cm do topo). |
| Numerar Clicando | `FIBRA_NUMERAR_MANUAL` | Numeração na ordem dos cliques: digite o número inicial (ex.: `10`, `P10`) e clique nos postes (ou nos textos deles) na ordem que quiser; cada clique já recebe o próximo número (P-10, P-11, P-12...), com o texto atualizado na hora. **Desfazer** volta o último clique, **Numero** muda o próximo número e Enter termina. No fim avisa os números que ficaram repetidos com postes que não foram clicados. **U** desfaz tudo. |
| Numerar Auto | `FIBRA_NUMERAR_AUTO` | Numeração automática: clique no primeiro poste (ou no texto dele) e digite o número dele (`1`, `P1` ou `P-01`); vale para todos os postes do desenho, ou só para os escolhidos com a opção **Selecionar** antes do clique. A numeração segue os cabos: continua pelo mesmo cabo até o fim (na esquina também) e depois entra nas derivações, como na numeração feita à mão; postes sem cabo entram no fim, pelo mais próximo. Pergunta se numera também as CTO e CEO desses postes, na ordem deles (CTO-01 no primeiro poste que tem CTO...). Com seleção, os números dos postes de fora são pulados. Atualiza atributo, texto e dados; **U** desfaz. |
| Tamanho | `FIBRA_TAMANHO_BLOCO` | Muda o tamanho de blocos já inseridos: selecione um ou vários e digite o novo tamanho (maior lado, em m) ou use **Fator** (2 = dobro, 0,5 = metade). Cada bloco continua no ponto em que foi inserido (CTO/CEO: no centro do símbolo) e o texto de identificação acompanha. Também funciona selecionando antes. |
| Padronizar | `FIBRA_PADRONIZAR_TAMANHOS` | Deixa postes, CTO/CEO, textos, setas de esforço, reservas e cordoalhas no tamanho da escala do desenho (o mesmo da inserção): o que foi colado de um desenho em outra escala fica igual ao resto. Com objetos selecionados antes, só eles. |

### Cadastro
Cadastro na plataforma da Energisa e o que fica à vista no projeto (na aba Fibra, o painel ao lado de Editar).

| Botão | Comando | Função |
|---|---|---|
| Cadastro | `FIBRA_CADASTRO` | O que já foi cadastrado na plataforma da Energisa. **Cadastrar** / **Pendente**: escolha o tipo (Todos, Postes, CTO, CEO, Cabos ou Outros: elétricos, amarrações, cordoalha e reserva) e selecione uma área ou clique nos objetos; nada aparece no desenho (para ver, use o Ver Cadastro). **Faltam** e **Feitos** mostram só as marcas vermelhas ou só as verdes. A linha de comando mostra quantos de cada tipo já foram cadastrados. |
| Ver Cadastro | `FIBRA_CADASTRO_VER` | Um clique mostra as marcas do cadastro e o seguinte esconde: círculo em volta de cada poste, caixa ou bloco e, no cabo, a linha na cor da marca (mesma espessura), **verde** se cadastrado e **vermelho** se falta, nas layers `FIBRA_CADASTRO_OK` e `FIBRA_CADASTRO_FALTA`, que não imprimem. As marcas são desenhadas na hora, com o desenho de agora. |
| Visibilidade | `FIBRA_VISIBILIDADE` | Janela que oculta objetos do projeto, na tela, nas folhas e na impressão (continuam no desenho e contam no relatório, no esforço e no memorial). Marque os tipos que ficam à vista (Postes, CTO, CEO, Cabos, Setas de esforço, Outros) e, pelo cadastro na Energisa, **Todos**, **Só os cadastrados** ou **Só os que faltam**; a janela mostra quantos ficam ocultos. O texto de cada poste e caixa, os textos dos vãos de cada cabo e a seta da reserva somem junto. As combinações viram **presets** (nome + Salvar preset), que valem para todos os desenhos (`Documentos\Fiber Plugin\visibilidade.txt`); já vêm Tudo, Só CTO e CEO, Postes CTO e CEO, Faltam cadastrar e Só cadastrados. Duplo clique no preset aplica. **Mostrar tudo** volta tudo à vista. Objeto desenhado depois entra à vista: aplique o preset de novo. |

### Google Earth

Na aba **Fibra**, Importar KML e Exportar KML ficam num botão só, **KML**, que abre a lista com os dois; o Importar
Ruas fica ao lado.

| Botão | Comando | Função |
|---|---|---|
| Importar KML | `FIBRA_IMPORTAR_KML` | Traz pontos, linhas e polígonos de um KML/KMZ para o desenho, na zona UTM do projeto (veja abaixo). |
| Exportar KML | `FIBRA_EXPORTAR_KML` | Gera um KMZ (ou KML) do projeto para abrir no Google Earth (veja abaixo). |
| Importar Ruas | `FIBRA_IMPORTAR_RUAS` | Baixa as ruas do OpenStreetMap de uma área e desenha na posição UTM do projeto, com nomes e mapa de fundo opcionais. **Só os nomes** escreve só os nomes das ruas, sem as linhas (veja abaixo). |
| Importar Rede | `FIBRA_IMPORTAR_REDE` | Desenha a rede de um mapa KMZ/KML (POP, CEO, CTO e cabos) com os elementos do plugin, por partes. Botão à parte do Importar KML (veja abaixo). |

### Documentos e Pranchas

Na aba **Fibra**, os do painel Documentos (Verificar Projeto, Gerar Relatório, os dois memoriais, Coordenadas dos
Postes, Norma NDU 009 e Produção do Dia) ficam num botão só, **Documentos**, que abre a lista com o ícone e a
descrição de cada um. No menu `FIBRA` eles aparecem como os outros.

| Botão | Comando | Função |
|---|---|---|
| Verificar Projeto | `FIBRA_VERIFICAR` | Confere o desenho com a NDU 009 e marca cada não conformidade com um círculo vermelho numa layer que não imprime (`FIBRA_VERIFICACAO`). Os problemas do mesmo poste ficam num texto só, um embaixo do outro, com o número da lista da linha de comando; textos de postes vizinhos não se sobrepõem. Veja abaixo. |
| Gerar Relatório | `FIBRA_RELATORIO` | Excel (.xlsx) com as abas **Resumo** (logo depois dos postes, as **ancoragens desenhadas**, que são os blocos do botão Amarração: total, por bloco quando há mais de um, postes com ancoragem e postes com cabo ainda sem), **Postes** (tipo, altura, nominal, coordenadas, esforço no cabo, seta, ancoragens do poste, a 20 cm do topo, existente e total), **CTO e CEO**, **Esforços** (todos os postes ocupados, com as ancoragens de cada um; coluna Seta: Sim, Falta, Desatualizada ou Dispensada), **Cabos**, **Tabela A (NDU 009)** (obrigatória no projeto; as ancoragens de cada poste vão numa coluna depois das da norma) e **Verificação NDU 009**. |
| Memorial Descritivo | `FIBRA_MEMORIAL` | PDF do memorial para a concessionária (veja abaixo). |
| Memorial de Esforço | `FIBRA_MEMORIAL_ESFORCO` | PDF só com o cálculo de esforço mecânico: identificação do projeto, parâmetros, dados mecânicos dos cabos, resumo, esforço resultante em cada poste e conclusão com a assinatura do responsável técnico. |
| Coordenadas dos Postes | `FIBRA_COORDENADAS_POSTES` | PDF com todos os postes em ordem de número: estrutura, ID Energisa, zona e coordenadas E e N (UTM SIRGAS 2000). Pede a Zona UTM se o desenho não tiver. |
| Norma NDU 009 | `FIBRA_NORMA` | Abre o PDF da NDU 009 da Energisa (versão 8.1, dezembro/2026), que vem junto com o plugin na pasta `Normas`. |
| Norma NBR 16752 | `FIBRA_NORMA_FOLHAS` | Abre o PDF da NBR 16752:2020 (folhas de desenho), a norma que o Gerar Folhas segue. A norma é da ABNT (vendida por ela) e não vem com o plugin: quem tem a norma coloca o PDF (com `16752` no nome) em `Documentos\Fiber Plugin\Normas`. |
| Produção do Dia | `FIBRA_PRODUCAO` | Quanto foi feito no dia, somando todos os desenhos: metros de cabo (no total e por tipo), CTO, CEO, postes, amarrações, reservas técnicas e cordoalha (veja abaixo). |
| Gerar Folhas | `FIBRA_GERAR_FOLHAS` | Abre uma janela com área do projeto, folha (A0 a A4), orientação, escala, sobreposição e nomes (cada opção com um **?** que explica o que ela faz), e a prévia das folhas sobre o desenho. Gera as folhas com moldura, carimbo (logo, empresa, responsável técnico, assinatura, articulação das folhas), marcas de dobra, legenda e viewport, prontas para PDF; também apaga as folhas geradas (veja abaixo). |
| Imprimir Folhas | `FIBRA_IMPRIMIR_FOLHAS` | Janela para gerar o PDF das folhas escolhidas: um PDF com todas ou um por folha, nome do arquivo, pasta, colorido ou preto e branco (veja abaixo). |

### Janelas
Todas as janelas do plugin mudam de tamanho pelas bordas (ou maximizam): maiores, os campos e tabelas esticam;
menores, até 75% do tamanho original, aparece a barra de rolagem, com o título, as abas e os botões sempre à vista.
Cada janela abre no último tamanho usado (guardado em `Documentos\Fiber Plugin\janelas.txt`; apague o arquivo para
voltar ao tamanho original).

### Projeto e Configurações
O botão **Configuração** (painel **Ajustes** da aba Fibra) abre a lista com as duas:

- **Configuração de Projeto** (`FIBRA_DADOS_PROJETO`): os dados deste projeto e os da empresa, nas abas **Projeto**,
  **Carimbo** e **Empresa**.
- **Configuração de Desenho** (`FIBRA_CONFIGURACOES`): o plugin e o que ele coloca no desenho, nas abas **Cabos**,
  **Postes**, **Tração**, **Nomes**, **Desenho** e **Atalhos**. Vale para todos os desenhos.

| Aba Projeto (Configuração de Projeto) | Função |
|---|---|
| Percurso, endereço, contrato, ART, início e prazo | Dados dos documentos (Memorial Descritivo, de Esforço e Coordenadas), que já abrem com eles preenchidos (veja abaixo). |
| Zona UTM | Zona e hemisfério do projeto (gravados no DWG). As coordenadas saem no formato `20 L` / `405110.92 m E` / `9032585.41 m S`, com a letra da faixa de latitude calculada por ponto. Não sabe a zona do lugar? Cole a coordenada dele no campo ao lado (ex.: `-8.7612, -63.9004` do Google Maps) e a zona e o hemisfério se preenchem sozinhos. Ao salvar com zona nova, as coordenadas dos postes e dos blocos com `COORDENADA_X`/`COORDENADA_Y`/`ZONA` são reescritas sozinhas, sem perguntar. Num desenho sem zona, a janela sugere a do último projeto. |
| Atualizar Coordenadas | Para projeto levado para outro lugar ou postes movidos: salva a janela (com a zona digitada) e reescreve, pela posição atual de cada bloco, o texto dos postes e os atributos de coordenada de todos os blocos. Se o desenho tiver geolocalização do AutoCAD em outra zona, ela passa para a do projeto. |
| Escala | Escala do desenho (1:500, 1:1000, 1:2000 ou outra): textos, setas de esforço e CTO/CEO novas saem no tamanho certo; ao trocar, oferece ajustar as anotações já desenhadas. **Por elemento...** abre a escala de cada elemento (veja Escala das anotações). |
| Pasta de Dados | Abre `Documentos\Fiber Plugin`, com o logo e as figuras do memorial (`Dados\Memorial`). |
| Atualizar Blocos | Salva a janela e roda o Atualizar Blocos: na primeira vez pergunta qual `BLOCOS.dwg` usar; daí em diante o plugin lê direto dele. Também troca no desenho aberto os blocos que mudaram e lista os blocos novos. **Trocar** escolhe outro arquivo; **Padrao** volta ao `BLOCOS.dwg` do plugin. |

| Aba Carimbo (Configuração de Projeto) | Função |
|---|---|
| Município, CEP | Vão na legenda das folhas do Gerar Folhas, com o percurso, o endereço da obra e a ART da aba Projeto. Ficam no DWG (e o último salvo em `projeto.txt`, como os da aba Projeto). |
| Conteúdo, área do projeto | Conteúdo da folha (padrão `PROJETO DE REDE ÓPTICA`) e a caixa marcada na legenda: **Urbana**, **Rural** ou nenhuma. |
| Projetista, e-mail do projetista | Quem desenhou o projeto, com o e-mail embaixo, na legenda. Vazio, fica o rótulo com o espaço para preencher à mão. O e-mail do responsável técnico fica na aba Empresa (**E-mail do representante**). |

A aba Projeto só grava se algo mudou nela. As outras abas têm os dados do plugin e o que ele coloca sozinho no
desenho, sem planilhas, e valem para todos os projetos (não ficam no DWG). A Empresa fica na Configuração de Projeto; as
demais, na Configuração de Desenho:

| Aba | Função |
|---|---|
| Cabos | Cadastro de cabos: acrescente, edite ou remova, e escolha para cada um a **cor** (paleta com as 255 cores do AutoCAD; sem cor própria, usa a cor padrão dos cabos), o **tipo de linha** (contínua, tracejada, traço e ponto, oculta...) e a **espessura** (0,00 a 2,11 mm). Isso vai para a layer do cabo; ao salvar, as layers dos cabos já lançados no desenho aberto mudam junto. A espessura aparece na tela com o botão "Mostrar espessura" (LWDISPLAY). Trocar o nome curto de um cabo já lançado faz o desenho perder o vínculo com o cadastro. |
| Postes | Modelos oferecidos no Inserir Postes (DT/CC, altura e esforço em daN). Modelo repetido fica em vermelho e não deixa salvar. Quando uma versão nova traz modelos novos, eles entram na lista de quem já tem a sua na primeira abertura, sem tirar nem mudar os que a pessoa cadastrou. |
| Tração | Tabela 08 da NDU 009: tração em kgf por faixa de fibras e vão (15 a 120 m). Usada quando os Parâmetros de Cálculo estão em "Tabela 08". |
| Empresa | Razão social, CNPJ, endereço, contatos, representante legal (com CREA, e-mail, RG e CPF) e concessionária, usados no Memorial Descritivo e na Tabela A; o representante, com o CREA e o e-mail, é o responsável técnico do carimbo das folhas. |
| Nomes | Prefixos dos postes, CTO e CEO (`P-`, `CTO-`, `CEO-`) e quantos dígitos tem o número (P-7, P-07, P-007...). Ao salvar, pergunta se atualiza os nomes já desenhados (texto e atributo do bloco). |
| Desenho | Altura dos textos e seta de esforço (em mm no papel na escala 1:1000), **tamanho dos blocos** (poste, CTO/CEO, itens elétricos e amarração; veja Escala das anotações), afastamento do cabo no roteamento automático (1,8 m), cores das layers (cabos sem cor própria, backbone (azul), textos dos postes, textos das CTO/CEO e setas de esforço) e a **layer das ruas**: nome (`RUAS`; não pode ser a 0 nem a Defpoints, que são do AutoCAD), cor, tipo de linha e espessura. Ao mudar a altura dos textos, pergunta se ajusta os textos já desenhados. |
| Atalhos | Atalho de cada comando (veja abaixo): mude, apague ou volte ao padrão. A coluna **Situação** avisa, enquanto você digita, quando o atalho já é um comando do AutoCAD ou de outro aplicativo, um comando LISP, um atalho do `acad.pgp` ou se repete com outro comando do plugin; com conflito, o Salvar não libera. Os atalhos novos valem na hora. |

**Restaurar padrão** volta a aba aberta para o que vem com o plugin. Tudo fica em `Documentos\Fiber Plugin`
(`cabos.txt`, `postes.txt`, `tracao.txt`, `empresa.txt`, `configuracoes.txt` e `atalhos.txt`); se algum arquivo
estiver bloqueado, a janela avisa e continua aberta para tentar de novo.

### Atalhos
Como os atalhos do próprio AutoCAD (L = LINHA, CO = COPIAR): digite o atalho na linha de comando e tecle Enter ou
Espaço. Os padrões começam com F (de Fibra) e não coincidem com os atalhos do `acad.pgp`. A dica de cada botão da aba
Fibra mostra o atalho. Ao abrir o AutoCAD, um atalho que passou a bater com outro comando não é registrado e aparece
um aviso na linha de comando.

| Atalho | Comando | Atalho | Comando |
|---|---|---|---|
| FF | Menu (FIBRA) | FMD | Memorial Descritivo |
| FLC | Lançar Cabo | FME | Memorial de Esforço |
| FRA | Roteamento Automático | FCO | Coordenadas dos Postes |
| FPO | Inserir Postes | FGF | Gerar Folhas |
| FCT | Inserir CTO | FIK | Importar KML |
| FCE | Inserir CEO | FEK | Exportar KML |
| FEL | Itens Elétricos | FIR | Importar Ruas |
| FAM | Amarração | FCF | Configuração de Desenho |
| FTC | Trocar Cabo | FPJ | Configuração de Projeto |
| FRT | Reserva Técnica | FPD | Produção do Dia |
| FCD | Cordoalha | FPT | Padronizar Tamanhos |
| FTP | Trocar Poste | FLB | Lançar Backbone |
| FRN | Renumerar | FCA | Esforço de 1 Cabo |
| FTB | Tamanho do Bloco | FID | ID Energisa |
| FET | Esforço Total no Poste | FZU | Zona UTM |
| FEP | Esforço no Percurso | FES | Escala do Desenho |
| FPA | Parâmetros de Cálculo | FAP | Pasta de Dados |
| FEX | Esforço Existente | FAB | Atualizar Blocos |
| FVP | Verificar Projeto | FXB | Exportar Blocos |
| FRE | Gerar Relatório | FSO | Sobre o plugin |
| FNO | Norma NDU 009 | FNA | Numeração Automática |
| FUC | Atualizar Coordenadas | FNM | Numerar Clicando |
| FIF | Imprimir Folhas | FRD | Importar Rede |
| FSP | Marcar Splitter | FCN | Cadastro Energisa |
| FVI | Visibilidade | FVC | Ver Cadastro |

### Só pela linha de comando
| Comando | Função |
|---|---|
| `FIBRA` | Menu com todas as ferramentas, com busca. |
| `FIBRA_CALCULAR_ESFORCO` | Esforço de um único cabo numa sequência de postes clicados. |
| `FIBRA_EXPORTAR_BLOCOS` | Copia os blocos do desenho aberto para dentro do `BLOCOS.dwg` escolhido no Atualizar Blocos. |
| `FIBRA_ZONA_UTM`, `FIBRA_ATUALIZAR_COORDENADAS`, `FIBRA_ESCALA`, `FIBRA_ABRIR_PASTA`, `FIBRA_ATUALIZAR_BLOCOS` | O mesmo que as partes da Configuração de Projeto, pela linha de comando. |
| `FIBRA_RIBBON` | Recria a aba "Fibra" (se ela sumir após trocar de espaço de trabalho). |
| `FIBRA_SOBRE` | Mostra a versão instalada, a escala e as pastas e o `BLOCOS.dwg` em uso. |
| `FIBRA_ID_ENERGISA` | ID do poste fornecido pela Energisa (ID_Poste da Tabela A): clique em cada poste e digite o ID (`-` apaga o ID). Ele passa a aparecer no texto do poste e na Tabela A. Sem botão por enquanto. |

## Memorial Descritivo (PDF)

O botão **Memorial Descritivo** gera o PDF que acompanha o pedido de ocupação de postes:

1. **Capa** com logo, percurso, solicitante, concessionária e contrato, responsável técnico e ART e os totais.
2. **Ofício** à concessionária, com a qualificação da empresa e do representante, o contrato e a assinatura.
3. **Memorial**: dados da empresa, objetivo, percurso, cabos ópticos, postes por tipo, cabos por tipo
   (lances e metragem), postes para aluguel e resumo de pontos de fixação.
4. **Cálculo de esforços**: parâmetros (normas, tração, flecha, altura de fixação, transferência ao topo),
   dados mecânicos dos cabos (fibras, peso, diâmetro, maior vão e tração), resumo e a **tabela de esforço
   resultante em cada poste** ocupado, com ou sem seta (intensidade, ângulo, no topo, se leva seta, existente,
   total, nominal e resultado; **SUBSTITUIR** quando passa do limite do item 14.2 d).
5. **Detalhamento de instalação** com as figuras A a E; a plaqueta traz logomarca, telefone, tipo de cabo e
   rota, a 300 mm do poste (a norma admite de 200 a 400 mm).
6. **Prazo e cronograma**, endereço da obra e responsável técnico, com assinatura.

É o conteúdo pedido no item 16.2 da NDU 009. Postes, CTO/CEO, cabos e esforços são levantados do desenho: o
esforço é calculado dos cabos lançados em todos os postes ocupados, inclusive os de passagem, que ficam sem seta (se
faltar seta em algum fim de rede ou ângulo, o comando avisa para rodar o **Esforço no Percurso**). Na janela você informa percurso (vai na capa e na plaqueta), endereço
da obra, local e data, **contrato de uso mútuo** (obrigatório na norma), **ART**, início e prazo da obra; esses
dados ficam gravados no DWG para a próxima vez. O PDF é gerado pelo Microsoft Edge (já vem no Windows),
sem abrir janela.

O **Memorial de Esforço** e as **Coordenadas dos Postes** são PDFs separados, com o mesmo visual (logo,
cabeçalho com o nome do documento, rodapé numerado) e a mesma janela de dados, que mostra só os campos usados
por cada um. Os dados são os mesmos do Memorial Descritivo: o que for digitado num vale para os outros.

**Dados do projeto salvos**: percurso, endereço da obra, contrato, ART, início e prazo ficam gravados no DWG e
também em `Documentos\Fiber Plugin\projeto.txt` (os últimos salvos, editável no Bloco de Notas). Num desenho
que ainda não tem algum desses dados, a janela já vem preenchida com o do arquivo. Para preencher antes, sem
gerar documento, use a aba **Projeto** da Configuração de Projeto. O local e a data vêm da cidade da empresa com a data do
dia. Esse arquivo fica fora do repositório, então os dados do projeto nunca vão para o GitHub.

- **Dados da empresa**: aba **Empresa** da Configuração de Projeto; campo vazio não aparece. Ficam em
  `Documentos\Fiber Plugin\empresa.txt`, só no seu computador (RG, CPF e endereço do representante são dados
  pessoais e nunca vão para o repositório, que é público).
- **Logo e figuras**: `Documentos\Fiber Plugin\Dados\Memorial` (`logo.png`, `fig-a-...` a `fig-e-...`; botão
  **Pasta de Dados**). Para trocar, substitua o arquivo mantendo o nome.

## Google Earth (KML/KMZ)

**Importar KML** lê arquivos do Google Earth ou de programas de GIS (KML ou KMZ, qualquer pasta, inclusive
MultiGeometry) e converte latitude/longitude para a zona UTM do projeto (SIRGAS 2000/WGS84):
- **Pontos**: como **Ícones** (o mesmo símbolo do Google Earth: triângulo, círculo, quadrado, alvo, losango,
  hexágono, estrela, casa ou marcador, com a cor e o tamanho do KML), como **Postes** (modelo escolhido na lista,
  numerados em sequência, com texto de identificação e coordenadas; DT entra com rotação 0°) ou **Ignorar**.
  A forma vem do código do ícone do Google Earth web, do nome do arquivo do ícone ou, nos ícones embutidos
  no KML/KMZ, da análise do desenho do ícone; o que não for reconhecido entra como ponto (círculo com cruz).
- **Linhas**: como **Cabos** (tipo escolhido na lista, com nome e metragem vão a vão, prontos para o cálculo de
  esforço), como **Linhas** (polilinhas) ou **Ignorar**.
- **Polígonos**: polilinhas fechadas.
- **Layers**: uma por forma de ícone (`KML-TRIANGULO`, `KML-CIRCULO`, `KML-QUADRADO`...), `KML-LINHAS` e
  `KML-POLIGONOS`; linhas e polígonos levam a cor do KML. Os símbolos são blocos `KML_<FORMA>` criados no desenho.
- Sem zona definida no desenho, a do primeiro ponto do KML é gravada como zona do projeto. Coordenadas muito fora
  da zona geram aviso.

**Exportar KML** gera um KMZ com as pastas **Postes** (modelo, tipo, ID Energisa, esforço, resultado e UTM;
postes acima do nominal em vermelho), **CTO e CEO**, **Equipamentos Energisa** e **Cabos** (uma cor por tipo,
com metragem e número de vãos). Precisa da zona UTM do projeto; se não houver, ela é perguntada.

## Importar Rede (mapa da rede em KMZ/KML)

**Importar Rede** desenha a rede de um mapa do Google Earth, como os pacotes exportados de sistemas de rede (um KML por
tipo: `01_POP`, `02_CAIXA-EMENDA_CEO`, `05_CAIXA-ATENDIMENTO_CTO`, `08_CABO_...`) ou um KMZ com pastas, já com os
elementos do plugin. É um botão à parte: o **Importar KML** continua como era.

- **Arquivos**: escolha um ou vários de uma vez (todos os KML de uma pasta do pacote, por exemplo) e, para os postes, o
  KMZ da base de postes da Energisa junto.
- **O que vira o quê**: pelo nome do arquivo ou da pasta e, se ele não disser, pelo nome do elemento:
  - `POP`/`OLT` → POP (casa vermelha com o nome, layer `FIBRA_POP`);
  - `CEO`/`EMENDA`/`HUB` → CEO e `CTO`/`ATENDIMENTO` → CTO, com o bloco do `BLOCOS.dwg`, o texto de identificação e o
    vínculo com o poste mais perto (se houver). O número vem do fim do nome (`CTO-SN-0005` → CTO-05); caixa sem
    número, ou com número já usado, pega o próximo livre;
  - linhas → cabos do plugin (layer do cabo, nome e metragem total no trecho mais longo), seguindo o traçado do mapa;
  - pontos de um arquivo `POSTE` do mapa (levantamento de campo) → ficam de fora: os postes vêm da base da Energisa;
    outros pontos → ponto com o nome (layer `FIBRA_MAPA_PONTOS`).
- **Postes da base da Energisa**: o KMZ da base (pontos sem nome, com ID, TIPO_DE_PO, HEIGHT, ESFORÇO, MATERIAL_1 e
  CÓDIGO_DO_ como `DT11/400` nos dados de cada um) é reconhecido sozinho. A base tem a região inteira (mais de 100 mil
  postes): o plugin lê o arquivo aos poucos e guarda só os postes da região do mapa da rede e do que já está desenhado
  (com uns 300 m de folga); sem nenhum dos dois, pede para marcar a área. Cada poste entra como poste do plugin: Duplo T
  ou Circular, altura e esforço do código (`DT11/400` → 11/400) e o **ID Energisa** preenchido. Poste de madeira
  (`MD11/Leve`) fica **sem esforço**, porque não tem como medir: o texto mostra `11/MADEIRA` e o cálculo, "SEM NOMINAL".
  Os postes entram numerados de norte para sul (o Numerar Auto refaz seguindo os cabos), com DT na rotação 0°, e antes
  das caixas, que já se ligam a eles. O poste já desenhado vale: o da base a até 5 m de um poste do desenho, ou com o
  mesmo ID Energisa, não entra. Inserir Postes continua igual (o modelo é o que você escolher).
- **Janela**: um grupo por linha (arquivo e, nos cabos, a cor da linha: "08_CABO_derivacao · verde"), para marcar o que
  entra, escolher o cabo do grupo e se é backbone. O cabo que diz as fibras na descrição ou no nome ("USA 17 - CABO DE
  24", "CABO OF.48", "12FO") entra como o cabo do catálogo com esse número de fibras, da mesma linha (ASU-80, 120...) do
  cabo do grupo; se o catálogo não tiver, entra com o cabo do grupo e o resumo avisa.
- **Por partes**: **Tudo** ou **Só uma área** (marcada no desenho, com o mapa de fundo ou as ruas já importadas). O cabo
  que passa pela área entra inteiro. O que já está no desenho (CTO/CEO/POP a menos de 2 m, o mesmo cabo) não entra de
  novo, então dá para ir importando uma área de cada vez. **Postes da base**: todos na área ou **só perto dos cabos**
  (a até 15 m de um cabo do mapa ou do desenho), para não trazer os postes das ruas sem rede.
- **Cabos**: **pelo traçado do mapa** (esquina a esquina, com o nome e a metragem total) ou **ligados aos postes** (já
  vem marcado quando há postes, da base ou do desenho). Ligado aos postes, o cabo passa pelos postes a até 12 m da linha
  do mapa, na ordem ao longo dela, vão a vão como o Lançar Cabo (nome e metragem de cada vão), e o Esforço no Percurso
  funciona nele. De dois postes quase no mesmo ponto da linha (os dos dois lados da rua) entra o mais perto dela; esquina
  sem poste perto fica como vértice (o Esforço no Percurso marca SEM POSTE ali); cabo sem nenhum poste perto fica pelo
  traçado do mapa. Os cabos que vieram do mapa ficam marcados: rodando o Importar Rede de novo com "Ligados aos postes"
  (por exemplo, depois de importar mais postes ou de desenhar os que faltavam), eles passam pelos postes novos, com os
  textos refeitos. Ligar de novo com os mesmos postes não muda nada. Cabo lançado à mão nunca é mexido, e o Trocar Cabo
  tira a marca do cabo trocado.
- Sem zona UTM no desenho, a do mapa vira a zona do projeto.
- Pelo traçado do mapa, a metragem é a total de cada cabo; o esforço e a metragem vão a vão vêm quando ele é ligado aos
  postes.

## Ruas do OpenStreetMap

**Importar Ruas** abre uma janela com todas as opções, baixa as ruas do OpenStreetMap (API Overpass, precisa de
internet) e desenha no Model já prontas, sem precisar de TRIM, BOUNDARY ou OVERKILL depois:
- **Forma da área**:
  - **Retângulo**: um número por lado, porque o retângulo é alinhado com o norte. Cada campo fica encostado no
    lado que define: Norte e Sul são latitudes (em UTM, valores de N), as linhas de cima e de baixo, em azul;
    Oeste e Leste são longitudes (em UTM, valores de E), as linhas da esquerda e da direita, em amarelo. Cada canto
    do desenho mostra, enquanto você digita, a latitude e a longitude que ele recebe.
  - **Centro e raio**: o quadrado em volta do ponto. Colar `-3.1019, -60.0250` (Google Maps) no campo da latitude
    preenche os dois campos.
  - **Marcar no desenho**: esconde a janela, você clica os dois cantos (ou o centro) e os campos se preenchem.
- **Coordenadas**: **Lat/Long** em graus decimais (`-3.1019`, `-3,1019`, `3.1019 S`, `3.1019 Sul`, `60.025 W`,
  `60.025 O`, `60.025 Oeste`) ou **UTM** em
  metros (`830710.50`, `9.656.678,58` e o formato dos textos do plugin, `405110.92 m E`). Trocar entre os dois
  converte o que já foi digitado.
- **Zona UTM**: a do projeto; sem ela, a digitada na janela (em lat/long pode ficar vazia: vem da longitude), que
  passa a ser a zona do projeto.
- A janela confere enquanto você digita e mostra o tamanho da área, ou o que está errado (lado trocado, UTM no
  campo de lat/long, área fora da zona, mais de 50 km). Os valores ficam gravados no DWG para a próxima vez.
- **Layer**: tudo (contorno, calçadas, eixos e nomes) vai para uma layer só, `RUAS` por padrão. Nome, cor (cinza
  por padrão, para os cabos aparecerem por cima), tipo de linha e espessura ficam na aba **Desenho** da
  **Configuração de Desenho**.
- **Desenho**:
  - **Contorno** (padrão): o leito de todas as ruas unido. Sai só o meio-fio: um contorno contínuo em volta de cada
    quadra, cruzamentos e rotatórias abertos, sem linhas sobrepostas. Vãos de menos de 60 cm entre pistas são
    fechados.
  - **Eixo**: a linha do centro de cada via.
  - **Contorno e eixo**: os dois.
  - **Só os nomes**: só os nomes das ruas, sem nenhuma linha (para ruas que já estão no desenho, uma base da
    prefeitura, ou um desenho só com os nomes). O nome fica no eixo da rua do OpenStreetMap, apoiado no eixo se houver
    eixo desenhado ali.

  A largura vem da tag `width` do OSM, senão do número de faixas (3,3 m cada), senão do tipo de via
  (residencial 7 m, secundária 12 m...).
- Por padrão só as vias para veículos; calçadas, ciclovias e trilhas, se incluídas, têm o contorno unido à parte
  (não se misturam com o das ruas).
- **Nomes das ruas** (opção **Com os nomes das ruas**): o nome do OpenStreetMap (ou a sigla da rodovia, como
  `BR-174`, se ela não tiver nome) escrito na direção da rua e sempre de pé, com 2,5 mm no papel
  (acompanha a **Escala**). Só com o contorno o nome fica no meio da rua; com o eixo, logo acima dele. Os trechos
  da mesma rua são juntados: cada rua recebe um nome, repetido a cada 400 m (em 1:1000) nas longas, e trechos
  mais curtos que o texto ficam sem nome.
- **Ruas no desenho**: se a área já tem linhas de rua (na layer das ruas, de uma importação anterior, ou numa layer
  com nome de rua, como `RUA`, `MEIO-FIO`, `QUADRA` ou `SISTEMA VIARIO`, soltas no Model ou dentro de um XREF ou
  bloco, como a base da prefeitura), a janela avisa quantas. **Só os nomes** (em Ruas como) já vem marcado quando
  as ruas do desenho cobrem a maior parte da área; com só um trecho num canto, as ruas são desenhadas, a não ser que
  você marque. Os nomes que o plugin já tinha escrito na área (na layer das
  ruas) e que são escritos de novo agora são trocados, para não ficarem dois; o de rua que não ganha nome agora
  fica. **Usar a área delas** preenche a área com o retângulo das ruas que já estão no desenho (linhas soltas longe
  delas, como uma legenda, ficam de fora).
- **Mapa de fundo** (sai mesmo que a área não tenha ruas no OpenStreetMap):
  - **Mapa do OpenStreetMap** (não precisa de conta nenhuma): o plugin baixa a imagem do mapa da área (ruas, quadras
    e nomes; não é foto de satélite) e coloca no desenho, atrás das ruas e no mesmo lugar delas (a menos de 1 m numa
    área de 6 km), na layer `FIBRA_MAPA`, um pouco clara para o desenho ficar à frente. Sai na impressão. O detalhe
    vem do tamanho da área (até 144 partes do mapa: cerca de 0,6 m por pixel numa área de 1 km, 2,4 m numa de 6 km).
    O arquivo da imagem (PNG) fica na pasta `<desenho>_mapas`, ao lado do DWG (com o desenho ainda sem salvar, em
    `Documentos\Fiber Plugin\Mapas`): mande essa pasta junto quando enviar o desenho. Pedir o mapa de novo na mesma
    área troca a imagem anterior. O crédito "© colaboradores do OpenStreetMap", que a licença exige, vai no canto
    da área. Esc cancela o download.
  - **Satélite Esri** (não precisa de conta; **só para estudo, uso não comercial**, como pedem os termos da Esri): a
    foto de satélite da Esri (World Imagery) da área, baixada e colocada igual ao mapa do OpenStreetMap, atrás das
    ruas e no mesmo lugar delas, na layer `FIBRA_MAPA`, com o crédito da Esri no canto da área. Mais detalhe que o
    mapa: até 484 partes (cerca de 1,2 m por pixel numa área de 6 km, 0,6 m numa de 2 km). Arquivo JPG na mesma
    pasta `<desenho>_mapas`. Para uso comercial, a Esri pede uma conta paga.
  - O mapa do próprio AutoCAD (`GEOMAP`) não é usado: ele só funciona com o AutoCAD conectado à conta Autodesk e, ligado
    sem o login, não mostra nada e trava tentando baixar. Desenho aberto com o `GEOMAP` ligado e sem login tem ele
    desligado sozinho, com aviso. A geolocalização gravada pelas versões até a 1.9.56 (que mandava o `GEOMAP` para o
    lugar errado) é consertada sozinha ao rodar o Importar Ruas.
- Tudo é cortado reto na borda da área.
- **Georreferenciado**: as coordenadas do desenho são as UTM do projeto, e o DWG recebe a geolocalização do
  AutoCAD (`SIRGAS2000.UTM-<zona>`, ou `UTM84-<zona>` se a biblioteca do AutoCAD não tiver o SIRGAS), em metros.
  Uma geolocalização que o desenho já tenha não é alterada (só avisa se a zona for outra).
- O servidor público do Overpass às vezes recusa por excesso de uso; o plugin tenta de novo e usa servidores
  reservas. Áreas com mais de 5 km de lado podem demorar. Durante o download o AutoCAD continua respondendo e
  **Esc** cancela na hora.

Os dados são dos colaboradores do OpenStreetMap (licença ODbL) e a largura das ruas é aproximada: para projeto
executivo, confira com a base oficial do município.

## Folhas para impressão (PDF)

`FIBRA_GERAR_FOLHAS` monta o jogo de pranchas a partir do Model, numa janela em que cada opção tem um botão **?**: o
clique mostra num balão o que ela faz (fecha ao clicar fora ou com Esc). O **?** fica azul quando tem um aviso (escala
diferente da do desenho, folhas que serão substituídas). A janela acompanha a escala da tela do Windows (125%, 150%...):

1. **Área do projeto**: **Marcar no desenho** (a janela some e você clica os dois cantos), **Área da rede** (onde há
   postes, cabos e caixas do plugin, com uma folga) ou **Desenho todo**. Na próxima vez volta a área usada.
2. **Folha**: tamanho (A0 a A4) e orientação: **Automática** (o plugin testa paisagem e retrato e fica com a que dá
   menos folhas), **Paisagem** ou **Retrato**. O **?** mostra as medidas do papel e quantos metros do desenho cabem em
   cada folha.
3. **Escala** (padrão: a do desenho, em Configuração de Projeto; aceita `1000`, `1:1000` ou `1.000`). Se for outra, o **?**
   avisa quanto os textos e símbolos saem maiores ou menores na folha. **Sobreposição** entre folhas vizinhas (padrão 5%,
   de 0 a 50%; o **?** mostra em metros) e **prefixo dos nomes** (padrão `FL`; se já existem folhas com ele, o resumo avisa
   que elas serão substituídas e o botão vira **Apagar e gerar novas**).
4. A **prévia** mostra o desenho com a grade: as folhas que serão criadas (azuis, com o nome) e os pedaços sem nenhum
   elemento do desenho, que ficam de fora (tracejados). Embaixo, o resumo: quantas folhas, a orientação, a grade e os
   pedaços vazios. Escala ou área que dariam folhas demais (mais de 300) são recusadas, com a sugestão de uma escala. O **?** da prévia
   explica as cores e o que cada folha terá.
5. As escolhas ficam gravadas no desenho para a próxima vez. Cada folha vira um layout (`FL-01`, `FL-02`...) com:
   - configuração de página **DWG To PDF**, papel do formato escolhido, plotagem 1:1;
   - folha pela **NBR 16752:2020** (folhas de desenho): quadro com margem de 20 mm à esquerda e 10 mm nas demais, linha
     de 1,0 mm (A0 e A1) ou 0,7 mm (A2 a A4); **malha de referência** na margem (campos de 50 mm a partir do meio, números
     em cima e embaixo, letras dos lados, sem I e O; no A4 só em cima e à direita); **marcas de centro** nos quatro lados
     (entram só 3 mm no quadro; a de baixo para na linha do quadro quando dá no carimbo) e **marcas de corte** em L (10 x 5 mm) nos cantos;
   - **legenda** (carimbo) de 180 x 49 mm deitada no canto de baixo à direita, em dois blocos lado a lado: **logo** com o
     nome da empresa, projeto (o percurso da rede, ou o nome do desenho), endereço, município e CEP; **responsável
     técnico** com o CREA, a ART e o e-mail, espaço com linha para a **assinatura** (ou a imagem
     `Dados\Memorial\assinatura.png`, se existir), **conteúdo**, **área do projeto** (rural ou urbana), **projetista** com o
     e-mail, escala, data e o número da folha. Os dados vêm da
     Configuração de Projeto (abas Projeto, Carimbo e Empresa); a logo é a do memorial (`Dados\Memorial\logo.png`);
   - colado na legenda, embaixo, o quadro com a **seta do norte** e a **legenda** em português dos símbolos usados no
     desenho (postes DT/CC, CTO, CEO, equipamentos, cabo projetado, backbone e seta de esforço), como pede o item 16.3 da
     NDU 009, em colunas: o quadro tem a largura dos símbolos que o desenho tem, e a faixa tem altura para todos;
   - à esquerda (até 120 mm), a **articulação das folhas**: um viewport com o desenho todo, pequeno, e por cima a
     divisão, com cada folha no lugar dela e o número, a folha atual hachurada (pintada, se ficar pequena demais no mapa) e
     o formato no canto de baixo à esquerda (**FOLHA A2**). Sobrando espaço à esquerda, o nome do desenho. No A4 deitado e
     no A3 em pé, o norte e os símbolos ficam numa faixa em cima da legenda; no A4 em pé, a articulação também;
   - na margem esquerda, em pé, os avisos da **Lei 5.194/66** (alterações só pelo autor do projeto) e da **propriedade dos
     desenhos**, fora das marcas de dobra;
   - **marcas de dobramento** tracejadas na margem (figura 21 da NBR 16752: a cópia dobrada fica do tamanho A4 com a
     legenda à vista): a partir da direita, A0 190 + 109,5 + 109,5 + 190 + 190 + 190 (sobra 210), A1 190 + 125,5 + 125,5 +
     190 (sobra 210), A2 192 + 192 (sobra 210), A3 190 + 105 (sobra 125); dobras horizontais de 297 em 297 mm a partir de
     baixo; no A0, A1 e A2, as pontas da dobra do canto superior esquerdo (de 105 mm no alto até 297 mm na borda
     esquerda). A4 não tem dobra;
   - viewport travado na escala exata, na largura toda do quadro, mostrando o pedaço correspondente. A divisão cobre o
     desenho que está dentro da área escolhida, centralizada nele (uma área marcada com folga de um lado não deixa o
     desenho encostado num canto das folhas).
6. No Model aparecem os retângulos e nomes das folhas (layer `FIBRA_FOLHAS`, que não imprime).

Para gerar o PDF, use o botão **Imprimir Folhas** (abaixo) ou o comando **PUBLICAR** (PUBLISH) do AutoCAD.
Com folhas do mesmo prefixo no desenho, **Apagar e gerar novas** apaga e cria de novo, e **Apagar folhas** só apaga (as
folhas e o quadro delas no Model, depois de confirmar). **Atualizar carimbo** refaz só a moldura e o carimbo das folhas
do prefixo com os dados de agora (ex.: depois de mudar o projetista ou o endereço na Configuração de Projeto) e a data de
hoje: os viewports ficam como estão, e o que você pôs nas folhas em outras layers também. O comando só abre na aba **Model**: numa folha, uma janela avisa
para ir ao Model. O desenho deve estar em metros.

**Imprimir Folhas** (`FIBRA_IMPRIMIR_FOLHAS`, painel Pranchas) abre uma janela para gerar o PDF das folhas:

- **Folhas**: a lista das folhas (layouts) do desenho, na ordem das abas, com o papel de cada uma; vêm marcadas as do
  prefixo do último Gerar Folhas (ou todas). **Todas** e **Nenhuma** marcam e desmarcam.
- **Um PDF com todas** (as folhas uma atrás da outra, num arquivo) ou **Um PDF por folha**.
- **Nome do arquivo** e **Pasta** (padrão: o nome e a pasta do desenho). Num PDF por folha, cada arquivo leva o nome
  antes do nome da folha (`Projeto - FL-01.pdf`); sem nome, só o da folha (`FL-01.pdf`).
- **Colorido** ou **Preto e branco** (tabela monochrome do AutoCAD) e **Abrir o PDF quando terminar**.

Cada folha sai com a configuração de página dela pela impressora DWG To PDF; a de outra impressora vai para o papel do
mesmo tamanho. PDF aberto no leitor não pode ser substituído: a janela avisa para fechar. As escolhas ficam gravadas no
desenho.

## Escala das anotações

Os textos dos vãos, os textos de identificação, a seta de esforço e o símbolo da CTO/CEO têm tamanho
definido para **1:1000** (texto de 2 mm e CTO/CEO de 7 mm no papel). Na **Escala** da Configuração de Projeto você informa a
escala do projeto e tudo passa a ser criado proporcionalmente: em 1:2000 fica o dobro, em 1:500 a metade.
A escala fica gravada no próprio DWG, e desenhos sem escala definida usam 1:1000.

**Tamanho dos blocos** (Configuração de Desenho, aba Desenho): o tamanho padrão em que cada bloco entra, em mm no papel na
escala 1:1000 (maior lado do desenho do bloco): **Poste**, **CTO/CEO** (7 mm), **Itens elétricos** e **Amarração**.
Campo vazio = o tamanho em que o bloco foi desenhado no `BLOCOS.dwg`, como sempre foi. Em outra escala o tamanho
acompanha (o poste segue a escala do ícone dos postes). Ao salvar um tamanho novo, o plugin pergunta se ajusta os
blocos já desenhados no desenho aberto; o Padronizar Tamanhos e a troca de escala também usam estes tamanhos. Itens
elétricos e amarrações sem tamanho padrão ficam como estão nesses ajustes.

Ao trocar a escala (ou rodar o `FIBRA_ESCALA` com a mesma), o comando oferece deixar o que já está desenhado **no
tamanho da escala**: altura dos textos (com o afastamento do cabo junto), setas de esforço (em torno do poste),
símbolo das CTO/CEO, bloco do poste, reservas técnicas e cordoalhas. Cada elemento vai para o tamanho que a escala
manda, o mesmo da inserção, e não só multiplicado: o que veio de outro desenho em outra escala, ou foi aumentado à mão,
fica igual ao resto. O bloco do poste tem escala própria (1:1000 por padrão, veja abaixo). O que estiver em layer
travada fica como estava, e o comando avisa quantos.

**Padronizar Tamanhos** (`FIBRA_PADRONIZAR_TAMANHOS`, painel Editar): deixa tudo no tamanho da escala atual sem trocar
a escala, por exemplo depois de colar postes de um desenho em outra escala. Com objetos selecionados antes, só eles
(a seta de esforço vai inteira). Tamanho mudado de propósito com o botão **Tamanho** também volta ao da escala: para
postes ou CTO maiores em todo o desenho, use a escala por elemento.

**Escala por elemento** (botão **Por elemento...** ao lado da escala): cada elemento pode ter a sua escala 1:X, com o
**ícone** e o **texto** separados. Campo vazio = escala do desenho.

| Elemento | Ícone | Texto |
|---|---|---|
| Postes | bloco do poste (padrão 1:1000, o tamanho em que foi desenhado no `BLOCOS.dwg`) | número, 11/300 e coordenadas |
| CTO e CEO | símbolo | CTO-01, CEO-01 |
| Cabos | — | nome e metragem nos vãos |
| Setas de esforço | seta com os textos | — |

A linha **Todos** preenche a coluna inteira de uma vez (todos os ícones ou todos os textos). As escalas ficam
gravadas no DWG. Ao salvar com escala nova (do desenho ou de algum elemento), o plugin pergunta se deixa o que já está
desenhado no tamanho dela: cada tipo vai para o tamanho da sua escala, inclusive os blocos dos postes e das CTO/CEO (no
lugar, com o texto acompanhando).

## Verificação com a NDU 009

O botão **Verificar Projeto** lista na linha de comando (e na aba *Verificação NDU 009* do relatório):

| Tipo | O que confere | Item da NDU 009 |
|---|---|---|
| Erro | Esforço total (projeto a 20 cm do topo + existente) acima do nominal do poste | 8.1 |
| Erro | Esforço do projeto acima de 50 daN em poste de até 300 daN ou de 100 daN em poste de 600 daN ou mais: substituição do poste | 14.2 d |
| Aviso | Esforço do projeto acima de 50 daN em poste entre 300 e 600 daN (a norma não fixa limite para eles) | 14.2 d |
| Erro | Cabo terminando (encabeçamento) em poste abaixo de 300 daN | Anexo B 2.2.19 nota I |
| Erro | Cabo em poste com trafo, chave, religador, regulador ou banco de capacitores | 8, nota I |
| Erro | Mais de uma CTO ou mais de uma CEO no mesmo poste | 17.4 nota IV, 17.5 g |
| Erro | CTO/CEO em poste com equipamento da Energisa ou para-raios | 17.5 c |
| Aviso | CTO/CEO em poste com deflexão de 45° ou mais (confira se é esquina) | 17.5 c |
| Erro | Cabos que somam mais de 1.680 kg/km ou 65 mm num ponto de fixação | 8 i |
| Erro | Vão em que, com flecha de 1%, o cabo fica abaixo da altura mínima ao solo | Tabela 02 |
| Erro | Vão maior que o vão para o qual o cabo é feito (ASU-80: 80 m, ASU-120: 120 m, pelo nome do cabo) | vão do cabo, pelo fabricante (fora da NDU) |
| Aviso | Vão acima de 120 m, onde a Tabela 08 termina (a tração é estendida na mesma proporção) | Tabela 08 |
| Aviso | Vão acima de 60 m (considerar vento e temperatura) | 16.3 i |
| Erro | Ponta ou ângulo de cabo sem poste (a seta é do poste: inserir o poste) | Anexo B 2.2.18 |
| Aviso | Fim de rede, derivação ou ângulo acima de 10° sem a seta de esforço | Anexo B 2.2.18 |
| Aviso | Seta com valor diferente do cálculo atual (cabo mudou depois dela, ou seta do modo Cabo) | 16.3 h |
| Aviso | Seta em poste de passagem, que a norma dispensa (sobra de cálculo anterior) | Anexo B 2.2.18 |

Com mais de 10 avisos do mesmo tipo de seta (por exemplo, num desenho de versão antiga, com seta em todos os postes),
eles viram um aviso só para o projeto: um **Esforço no Percurso** resolve todos.

Os equipamentos são os blocos do grupo Elétricos, ligados ao poste mais próximo (até 10 m). Não são
verificados: orientação dos postes DT, drops por vão e afastamentos da rede elétrica.

## Premissas de cálculo

**Esforço nos postes** (NDU 009, Anexo A)
- Tração de cada vão pela **Tabela 08 da NDU 009** (cabo de fibra óptica autossustentado, flecha de 1%, sem
  vento), por faixa de número de fibras e vão, com interpolação entre os vãos da tabela
  (aba **Tração** da Configuração de Desenho). O número de fibras vem da coluna `Fibras` do cadastro de cabos ou do nome
  ("06F.O"). Em **Parâmetros** dá para usar o peso do cabo: `T = p·L² / (8·f) = 12,5 · p · L` (p em kgf/m).
- O esforço no poste é a soma vetorial das trações dos vãos que chegam nele (método analítico, Anexo A itens 14 e
  15). Cada vértice dos cabos é ligado ao poste mais próximo (até 10 m) e o cálculo sai do centro do poste; de cada
  cabo é considerado o vértice mais próximo dele.
- O resultado é **transferido a 20 cm do topo**: `Ft = F · hc / h`, com altura útil `h = L − e` e engastamento
  `e = L/10 + 0,60 m`; `hc` é a altura de fixação do cabo (padrão 5,40 m). Num poste de 11 m, Ft = 0,58 · F.
- O **esforço existente** no poste (redes da Energisa e outras ocupantes) é somado ao do projeto antes de
  comparar com o nominal. A soma é direta (pior caso, os dois no mesmo sentido).
- O esforço nominal vem do modelo escolhido no `FIBRA_INSERIR_POSTE` (ou, em desenhos antigos, do nome do
  poste). Ele segue a norma em daN e é convertido para kgf: `DT 11/200` → 200 daN = 204 kgf.
- **Limite do item 14.2 d**: o esforço do projeto no poste (o valor da seta, a 20 cm do topo, convertido de kgf para
  daN) acima de 50 daN em
  poste de até 300 daN, ou de 100 daN em poste de 600 daN ou mais, exige a substituição do poste.
- **Onde vai a seta** (Anexo B, 2.2.18): a representação do esforço é obrigatória em todo poste de **fim de rede**,
  de **derivação** (um cabo termina no poste enquanto outro passa, ou os cabos que terminam saem para lados
  diferentes: é ancoragem, igual ao fim de rede) e em todo poste com **deflexão acima de 10°**; onde o esforço
  resultante é nulo ela é dispensada (item 16.3 h). Na derivação o esforço soma todos os cabos do poste: os que
  passam entram com os dois vãos e o que deriva com um só. O relatório, o memorial e a linha de comando mostram a
  situação de cada poste: Fim de rede, Derivação, Ângulo (x°) ou Passagem. Nos demais postes não vai seta, mas o
  esforço continua calculado e aparece no memorial, no relatório e no KML (item 13: esforço em cada poste). A seta
  mostra o esforço do projeto a 20 cm do topo (`KGF`) e o ângulo da resultante (`ANG.`, anti-horário a partir do
  leste); a ponta dá o sentido.
- **Ponta ou ângulo de cabo sem poste** (a até 10 m): pela norma a seta é do poste, então ali não vai seta, e sim o
  aviso **SEM POSTE: insira o poste** (círculo vermelho na layer `FIBRA_ESFORCO_SEM_POSTE`, que não imprime). No
  relatório e no memorial o ponto aparece como "Sem poste", e o Verificar Projeto dá erro até o poste ser inserido.
  Depois de inserir o poste, o Esforço no Percurso troca o aviso pela seta.
- **Seta sem encostar em outros textos**: a seta fica sempre no formato do projeto, com o valor em cima e o ângulo
  embaixo, e os textos nunca saem desse lugar. Se um deles cair em cima do texto do poste, do vão ou de outra seta (ou
  do desenho de um poste ou caixa), a seta inteira, com os dois textos, anda mais para a ponta, na direção do esforço,
  até um comprimento de seta. Sem lugar livre, fica onde estava; para mudar de lugar, arraste a seta com os textos.
- **Não considera** vento, variação de temperatura nem desnível entre postes (a Verificação avisa os vãos
  acima de 60 m). Vãos acima de 120 m (fim da Tabela 08) e vãos maiores que o do cabo (ASU-80: 80 m) são avisados
  também nos comandos de esforço. Para um laudo formal, confirme com a concessionária.

## Produção do Dia

O botão **Produção do Dia** (`FIBRA_PRODUCAO`, painel Documentos) mostra quanto foi feito no dia, somando todos os
desenhos em que se trabalhou: **metros de cabo** (no total e por tipo), **CTO**, **CEO**, **postes**, **amarrações**
(ancoragens: blocos com "AMARRA" no nome, como os do botão Amarração; contadas a partir da 1.9.77), **reservas
técnicas** (as do comando Reserva Técnica e qualquer texto com "RESERVA", como "RESERVA TÉCNICA 25m": conta a reserva
e soma a metragem escrita) e **metros de cordoalha** (a do comando Cordoalha ou linhas na layer `FIBRA_CORDOALHA`).

- **Como conta**: só o que foi **desenhado no dia** e continua no desenho. O plugin anota o começo do dia de cada
  desenho (ao abrir, ou no primeiro comando do dia, se ficou aberto de um dia para o outro) e, a cada vez que ele é
  salvo, conta os objetos criados depois disso (pelo handle do AutoCAD, que só cresce). O que já estava no desenho e
  foi apagado **não desconta**: reaproveitar um projeto antigo como base para uma demanda nova e apagar o que era
  dele não deixa a produção negativa. O que foi desenhado e apagado no mesmo dia não conta.
- O que for colado de outro desenho (Ctrl+V) e o que o plugin refaz (rodar a Amarração de novo num poste troca as
  amarrações dele por novas) contam como desenhados no dia.
- **Salvar como**: o desenho novo começa do ponto em que o anterior foi salvo, então nada conta duas vezes. Desenho
  novo, ainda sem salvar, também entra (como "não salvo").
- Anotações de antes da 1.9.86 guardavam o desenho inteiro: nesses dias, o que foi apagado aparece como zero (não
  mais negativo).
- **Janela**: os números do dia, o cabo por tipo e os desenhos que mudaram (os abertos só para consulta não
  aparecem). As setas mudam o dia; **Copiar Resumo** copia o texto para colar numa mensagem e **Excel do Mês** gera a
  planilha do mês com a produção de cada dia, de cada desenho e de cada tipo de cabo.
- As anotações ficam em `Documentos\Fiber Plugin\Producao` (um arquivo de texto por mês). A contagem começa na
  instalação desta versão: os dias anteriores não têm anotação.

## Identificação dos elementos
Cabos, postes (inclusive esforço existente e ID Energisa), CTO/CEO e setas de esforço guardam seus dados em XData (aplicação `FIBRA_PLUGIN`), então
renomear layers não quebra os cálculos nem o relatório.

**Texto de cada poste e CTO/CEO**: ele guarda o bloco a que pertence; pode mover o texto que a numeração, o Atualizar
Coordenadas, a troca de nomes e a escala continuam atualizando ele (perto do poste, mais perto dele que dos outros, ou
com o número dele escrito). Em desenho copiado (COPY, ou copiar e colar de outro DWG) esse vínculo fica apontando para o
bloco original; aí o plugin acha o texto pelo lugar (até 15 alturas de texto, 30 m em 1:1000 com o texto padrão; o do
poste mais perto) e pelo número escrito nele, e corrige o vínculo. Se ele tinha criado um texto novo no lugar padrão por cima
disso, fica o texto que você moveu e o do lugar padrão é apagado; texto repetido exatamente em cima de outro também. Cabos desenhados por versões antigas do plugin
continuam sendo reconhecidos pelo nome da layer (`FIBRA_CABO_...`).

**Seta de esforço e CTO/CEO copiadas**: a seta copiada junto com o poste passa a ser do poste da cópia (recalcular o
original não apaga mais a seta da cópia, e recalcular a cópia troca a seta em vez de pôr outra por cima); a CTO/CEO
copiada fica com o poste perto dela no relatório, na Verificação e no KML. Os comandos que desenham (postes, CTO/CEO,
cabos, amarração, esforço) só rodam no Model: num layout, entre num viewport ou volte para a aba Model.
