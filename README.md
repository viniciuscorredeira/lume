<p align="center"><img src="assets/logo.svg" width="128" alt="Logo do Lume"></p>
<h1 align="center">Lume</h1>
<p align="center">O desempenho do seu PC num widget de vidro líquido, direto na área de trabalho do Windows.</p>
<p align="center"><img src="docs/widget.png" width="380" alt="Widget do Lume mostrando processador e placa de vídeo com temperatura, memória, disco e rede"></p>

## O que ele faz

- Mostra processador, placa de vídeo, memória, discos, rede e tempo ligado. Você escolhe o que aparece.
- Mostra a temperatura da placa de vídeo e, se você quiser, a do processador.
- O vidro distorce e desfoca o seu papel de parede de verdade.
- Fica na área de trabalho, atrás das janelas, sem ícone na barra de tarefas.
- Tem nove lugares prontos na tela, além da tela cheia, e pode aparecer em um monitor ou em todos.
- Tem cinco estilos de vidro, cores, tamanho, cantos e tema claro ou escuro.

## Como instalar

1. Baixe o `Lume-1.1.0.zip` na [página de versões](https://github.com/viniciuscorredeira/lume/releases/latest).
2. Extraia para uma pasta fixa, por exemplo `Documentos\Lume`. Não abra de dentro do zip.
3. Abra o `Lume.exe`.

O programa não tem assinatura digital, que é paga. Por isso, o Windows pode mostrar o aviso "O Windows protegeu o computador". Se você baixou desta página e quer continuar, clique em **Mais informações** e depois em **Executar assim mesmo**. O código está todo aqui, e você também pode [compilar o seu](#compilar).

Não precisa instalar mais nada: ele usa o .NET Framework 4, que já vem no Windows 10 e no 11.

## Como usar

| Para | Faça |
|---|---|
| Mudar de lugar | Arraste o widget, ou arraste na prévia dos ajustes, que mostra a área de trabalho de cada monitor |
| Usar um lugar pronto | Nos ajustes, clique no lugar do monitor ou ligue "Tela cheia" |
| Abrir os ajustes | Clique duas vezes no widget, ou uma vez no ícone perto do relógio |
| Fechar | Clique com o botão direito, no widget ou no ícone, e escolha **Fechar o Lume** |

**O Lume abre junto com o Windows.** Para mudar isso, desligue "Abrir junto com o Windows" nos ajustes.

Para remover, desligue essa opção, feche o Lume e apague a pasta. Se você instalou a temperatura da CPU, remova antes o leitor em Ajustes > Geral.

<picture>
  <source media="(prefers-color-scheme: light)" srcset="docs/ajustes-claro.png">
  <img src="docs/ajustes-escuro.png" alt="Ajustes do Lume: escolha do lugar do widget na tela">
</picture>

<picture>
  <source media="(prefers-color-scheme: light)" srcset="docs/aparencia-claro.png">
  <img src="docs/aparencia-escuro.png" alt="Ajustes do Lume: estilos de vidro, tamanho e cores">
</picture>

## Temperatura da CPU

Vem desligada. O Windows só libera esse sensor para um driver, então, ao ligar a temperatura do processador em Ajustes > Conteúdo, o Lume pede administrador uma vez e instala:

- o [PawnIO](https://pawnio.eu), driver aberto e assinado, baixado do GitHub oficial e conferido antes de abrir;
- um leitor em `Arquivos de Programas\Lume`, que uma tarefa do Windows abre ao ligar o PC, sem perguntar de novo.

O widget continua rodando sem administrador. Alguns jogos com antitrapaça podem reclamar desse tipo de driver. Funciona com processadores AMD Ryzen e Intel Core.

Depois de instalado, você liga e desliga a temperatura na hora, sem administrador. Desligada, o leitor fica dormindo.

Para tirar o leitor, use Remover em Ajustes > Geral. O PawnIO continua instalado, porque outros programas podem usá-lo; remova-o em Aplicativos instalados, no Windows.

A temperatura da GPU não precisa de nada disso.

## Desempenho

| | 1 monitor | 2 monitores |
|---|---|---|
| Processador, parado na tela | cerca de 0,02% | cerca de 0,04% |
| Memória | 12 a 13 MB | 13 a 15 MB |
| Tempo por quadro ao arrastar, tamanho 150% | 7,6 ms | 9,1 ms |

O programa tem cerca de 284 KB.

Medido num Ryzen 5 5600 com Radeon RX 7600, 32 GB de memória, Windows 11 Pro e monitores Full HD, atualizando a cada 2 segundos. A memória é a que o Gerenciador de Tarefas mostra. O uso de processador é a parte do processador inteiro. Em outro PC os números mudam.

A janela de ajustes é um processo separado e usa cerca de 160 MB enquanto está aberta. Ao fechá-la, essa memória é devolvida.

A prévia dos monitores mostra só a área de trabalho e a barra de tarefas, nunca os programas abertos. O desenho é pedido ao próprio Windows, só enquanto essa página está aberta, e fica apenas na memória: o Lume não salva nem envia essas imagens.

## Privacidade

O Lume não envia nada. Ele só acessa a internet se você ligar a temperatura da CPU, para baixar o PawnIO uma vez. As preferências ficam no `settings.ini`, ao lado do programa. Fora da pasta, ele só grava no Registro a opção de abrir com o Windows e, com a temperatura da CPU ligada, o leitor descrito acima.

## Limites conhecidos

- Foi testado em um único PC, com Windows 11, placa AMD e escala de 100%. Windows 10, placas NVIDIA ou Intel e outras escalas ainda não foram testados.
- O vidro reflete o papel de parede, não os ícones nem as janelas. Com papel de parede animado, ele usa a imagem que o Windows informa.
- Papel de parede "lado a lado" é tratado como centralizado.

Achou um problema? Abra uma [issue](https://github.com/viniciuscorredeira/lume/issues) com a versão do Windows, a placa de vídeo e uma imagem da tela.

## Compilar

Não precisa do Visual Studio: o compilador já vem no Windows. Feche o Lume e, na pasta do projeto, rode no PowerShell:

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

## Licença

[MIT](LICENSE). Os projetos de terceiros usados no Lume estão creditados em [THIRD-PARTY.md](THIRD-PARTY.md).
