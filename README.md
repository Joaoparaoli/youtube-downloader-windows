# YouTube Downloader para Windows

<p align="center">
  <img src="src/YouTubeDownloader/Assets/AppIcon.png" width="112" alt="Ícone do YouTube Downloader">
</p>

Aplicativo nativo, leve e portátil para baixar vídeos ou extrair áudio MP3 com `yt-dlp`. Permanece na bandeja do Windows, inicia automaticamente em segundo plano e salva vídeos e áudios em pastas separadas.

## Recursos

- Interface clara e minimalista.
- Download de vídeo na melhor qualidade disponível, com preferência por MP4.
- Extração de áudio MP3 em alta qualidade.
- Pastas automáticas em `Documentos\YouTube Downloader\Vídeos` e `Áudios`.
- Ícone de bandeja: fechar a janela apenas oculta o aplicativo; **Sair** encerra tudo.
- Uma única instância e um único download por vez.
- `yt-dlp`, FFmpeg, FFprobe e Deno executados apenas quando necessário.
- Configurações e plugins externos do `yt-dlp` são ignorados.
- Encerramento seguro da árvore de processos com Windows Job Object.
- Publicação autocontida para Windows x64; não exige instalação do .NET.

## Download

Baixe a versão pronta na seção [Releases](../../releases/latest). Extraia o ZIP e execute `YouTube Downloader.exe`.

O aplicativo pode ser iniciado diretamente na bandeja com:

```powershell
& '.\YouTube Downloader.exe' --background
```

## Compilar o projeto

Requisitos:

- Windows x64;
- SDK .NET 8;
- `yt-dlp.exe`, `ffmpeg.exe`, `ffprobe.exe` e `deno.exe` em `dependencies/` para gerar o pacote completo.

```powershell
dotnet test .\YouTubeDownloader.sln -c Release
dotnet build .\YouTubeDownloader.sln -c Release
```

O script `scripts/Publish.ps1` valida os hashes fixados das dependências, recusa reparse points e publica o pacote de forma transacional. Consulte [LEIA-ME.txt](LEIA-ME.txt) para versões, hashes, licenças e fontes correspondentes.

## Estrutura

```text
src/YouTubeDownloader/                Aplicativo Windows Forms
tests/YouTubeDownloader.Tests/        Testes unitários e de processo
tests/YouTubeDownloader.ProcessProbe/ Executável auxiliar dos testes
scripts/Publish.ps1                   Publicação portátil
```

## Uso responsável

Baixe apenas conteúdos para os quais você tenha autorização. O usuário é responsável por respeitar direitos autorais, permissões e os termos da plataforma.

## Observação sobre licenças

Este repositório inclui código próprio e integra ferramentas de terceiros. Os avisos, licenças e links de código-fonte das dependências distribuídas estão documentados em [LEIA-ME.txt](LEIA-ME.txt).
