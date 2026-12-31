<p align="center"><img src="assets/logo.svg" width="112" alt="Logo do Lume"></p>
<h1 align="center">Lume</h1>
<p align="center">Veja como está o seu PC num widget de vidro, direto na área de trabalho do Windows.</p>
<p align="center">
  <a href="https://github.com/viniciuscorredeira/lume/releases/latest/download/Instalar-Lume.exe"><b>Baixar para Windows</b></a>
  &nbsp;·&nbsp; <a href="#instalar">Instalar</a>
  &nbsp;·&nbsp; <a href="#usar">Usar</a>
  &nbsp;·&nbsp; <a href="https://github.com/viniciuscorredeira/lume/issues">Relatar um problema</a>
</p>
<p align="center"><img src="docs/capa.png" alt="Widget do Lume na área de trabalho, com processador e placa de vídeo em graus e em porcentagem, memória, disco e rede"></p>

O Lume mostra o uso e a temperatura das peças do PC sem abrir nenhuma janela. O vidro desfoca e distorce o seu próprio papel de parede, e o widget fica atrás dos programas, sem atrapalhar.

É gratuito, de código aberto e leve: cerca de 300 KB no disco e cerca de 12 MB de memória.

## O que ele mostra

| Item | O que aparece |
|---|---|
| **Processador** | Uso e, se você quiser, [temperatura](#temperatura-do-processador) |
| **Placa de vídeo** | Uso, temperatura e memória (VRAM) |
| **Memória e discos** | Porcentagem e GB, em uso ou livres |
| **Rede** | Velocidade de download e upload, em Mbps |
| **Sistema** | Tempo ligado e nome do PC |

Cada item liga e desliga separadamente. As barras ficam amarelas em 75% e vermelhas em 90%.

## Cinco vidros

<p align="center"><img src="docs/estilos.png" alt="Os cinco estilos de vidro: Vidro líquido, Brilhante, Cristal, Fosco e Sólido"></p>

Escolha um pronto ou ajuste desfoque, refração, brilho, cor e outros detalhes. Tamanho, largura, cantos e cor das barras também mudam.

## Instalar

1. Baixe o [**Instalar-Lume.exe**](https://github.com/viniciuscorredeira/lume/releases/latest/download/Instalar-Lume.exe).
2. Abra e clique em **Instalar**. Não precisa de administrador.
3. Pronto: o widget aparece na área de trabalho, e você já pode apagar o instalador.

O Lume fica em `%LocalAppData%\Programs\Lume`, só na sua conta, com atalho no menu Iniciar. Não precisa instalar mais nada: o .NET Framework 4, que ele usa, já vem no Windows 10 e no 11.

> [!NOTE]
> O Windows pode avisar que "protegeu o computador", porque o Lume não tem assinatura digital, que é paga. Se você baixou desta página e quer continuar, clique em **Mais informações** e em **Executar assim mesmo**. O código está todo aqui, e você também pode [compilar o seu](#compilar).

**Para atualizar:** abra o instalador novo e clique em **Atualizar**. Suas preferências ficam, inclusive para quem usava o Lume do zip.

**Para remover:** no Windows, abra Configurações > Aplicativos > Aplicativos instalados, procure por Lume e clique em **Desinstalar**.

<details>
<summary>Prefere sem instalar?</summary>

Baixe o `.zip` na [página da versão mais recente](https://github.com/viniciuscorredeira/lume/releases/latest), extraia para uma pasta fixa e abra o `Lume.exe`. Se você apagar a pasta, o Lume vai junto.

Para remover, desligue "Abrir junto com o Windows" em Ajustes > Geral e, se houver, remova o leitor de temperatura. Depois feche o Lume e apague a pasta.

</details>

## Usar

| Para | Faça |
|---|---|
| Abrir os ajustes | Clique duas vezes no widget ou uma vez no ícone perto do relógio |
| Mudar de lugar | Arraste o widget |
| Fechar | Clique com o botão direito no widget ou no ícone e escolha **Fechar o Lume** |

O Lume abre junto com o Windows. Dá para desligar em Ajustes > Geral.

### Posição

Clique em um dos nove lugares do monitor, arraste o widget na prévia ou use a tela cheia. Com mais de um monitor, escolha um deles ou todos.

<picture>
  <source media="(prefers-color-scheme: light)" srcset="docs/posicao-claro.png">
  <img src="docs/posicao-escuro.png" alt="Página Posição dos ajustes, com um monitor dividido em nove lugares">
</picture>

### Conteúdo

Escolha o que aparece e veja o resultado na hora.

<picture>
  <source media="(prefers-color-scheme: light)" srcset="docs/conteudo-claro.png">
  <img src="docs/conteudo-escuro.png" alt="Página Conteúdo dos ajustes, com uma chave para cada informação e a prévia do widget">
</picture>

### Aparência

Vidro, tamanho e cores, também com prévia.

<picture>
  <source media="(prefers-color-scheme: light)" srcset="docs/aparencia-claro.png">
  <img src="docs/aparencia-escuro.png" alt="Página Aparência dos ajustes, com os estilos de vidro, os tamanhos e as cores">
</picture>

## Temperatura do processador

A da placa de vídeo já vem ligada. **A do processador é opcional e vem desligada**, porque o Windows só libera esse sensor para um driver.

Ao ligar em Ajustes > Conteúdo, o Lume pede administrador uma vez e instala:

- o [PawnIO](https://pawnio.eu), um driver aberto e assinado, baixado do GitHub oficial e conferido antes de abrir;
- um leitor em `Arquivos de Programas\Lume`, que abre com o Windows por uma tarefa agendada.

Depois disso, a temperatura liga e desliga na hora, e o widget continua rodando sem administrador. Foi feito para processadores AMD Ryzen e Intel Core.

> [!WARNING]
> Alguns jogos com antitrapaça podem reclamar desse tipo de driver.

Para desfazer, use **Remover** em Ajustes > Geral. O PawnIO continua no PC, porque outros programas podem usá-lo. Se não precisar dele, remova em Aplicativos instalados, no Windows.

## Desempenho

| | 1 monitor | 2 monitores |
|---|---|---|
| Processador, com o widget parado | menos de 0,1% | menos de 0,1% |
| Memória, com o widget parado | 12 MB | 13 MB |
| Tempo para desenhar cada quadro ao arrastar | 3,3 ms | 4,3 ms |

Quando ninguém vê o widget, ele quase para: com o PC bloqueado ou a tela desligada, não lê nada, e coberto por uma janela, lê só a cada 30 segundos.

A janela de ajustes é separada: usa cerca de 100 MB enquanto está aberta e devolve tudo ao fechar.

<details>
<summary>Como foi medido</summary>

Versão 1.1.1, em dezembro de 2026, com as opções padrão: tamanho 100% e atualização a cada 2 segundos. Com 2 monitores, o widget aparece nos dois.

O PC tem Ryzen 5 5600, Radeon RX 7600, 32 GB de memória, Windows 11 Pro e monitores Full HD. A memória é a que o Gerenciador de Tarefas mostra, e o uso é a parte do processador inteiro. O arraste foi simulado, e o tempo é a mediana. Widgets maiores levam mais tempo, e em outro PC os números mudam.

</details>

## Privacidade

**O Lume não envia nada.** Ele só usa a internet se você ligar a temperatura do processador, para baixar o PawnIO uma vez.

- As preferências ficam no `settings.ini`, ao lado do programa.
- Fora da pasta, ele grava no Registro a opção de abrir com o Windows. O instalador cria os atalhos e o registro em Aplicativos instalados, e o leitor de temperatura só entra se você quiser.
- A prévia da página Posição mostra a área de trabalho e a barra de tarefas, nunca os programas abertos. Essa imagem fica só na memória, enquanto a página está aberta.

## O que ainda não foi testado

O Lume foi testado em um único PC, com Windows 11, processador e placa de vídeo AMD e escala de 100%. Windows 10, Intel, NVIDIA e outras escalas ainda não foram testados.

Dois limites conhecidos:

- O vidro reflete o papel de parede, não os ícones nem as janelas. Se ele for animado, vale a imagem que o Windows informa.
- Papel de parede "lado a lado" é tratado como centralizado.

Usa um PC diferente? [Conte como foi](https://github.com/viniciuscorredeira/lume/issues), com a versão do Windows, a placa de vídeo e uma imagem da tela.

## Compilar

Não precisa do Visual Studio: o compilador já vem no Windows. Feche o Lume e, na pasta do projeto, rode no PowerShell:

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

Para gerar também o instalador, na pasta `dist`:

```powershell
powershell -ExecutionPolicy Bypass -File setup\build.ps1
```

## Licença

[MIT](LICENSE). Os projetos de outras pessoas usados no Lume estão em [THIRD-PARTY.md](THIRD-PARTY.md).
