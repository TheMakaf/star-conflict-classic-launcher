# Star Conflict Classic Launcher

Source code of **SC Launcher**, the launcher of *Star Conflict Europe - Unofficial Server*
(a non-commercial community server; the game servers were shut down by the developer in 2026).
The code is here so anyone can see what it does; the game files it installs are in
[star-conflict-classic-mods](https://github.com/TheMakaf/star-conflict-classic-mods).

**Download:** [SC-Launcher.exe](https://star-conflict-eu-server.mak17.workers.dev/launcher/SC-Launcher.exe)
(from the [server's website](https://star-conflict-eu-server.mak17.workers.dev/)). Code signing: SignPath Foundation
(see [Code signing policy](#code-signing-policy)).

- `Program.cs`: the whole launcher (C#, .NET Framework 4, one file). Build steps: `BUILD.md`.
- The client files it installs into the game's `data\` folder (login screen, avatars, corporation emblems,
  UI fixes, trade tax, Project Crystal) live in [star-conflict-classic-mods](https://github.com/TheMakaf/star-conflict-classic-mods).
  The live set and its SHA-256 hashes come from the signed manifest on the server's website; the launcher checks every file.
- `README_EN.txt` / `README_RU.txt`: how to use it. `launcher-config.ini`: optional settings.

The launcher needs an existing Steam installation of Star Conflict. It changes only the files listed
in the manifest, keeps the originals and restores them with "Remove modification".

What it does on a player's PC:
- downloads the mod manifest, the listed files and the news from the server's websites and checks every file by SHA-256;
- only if the player ticks the tunnel box (players whose ISP blocks the server): installs the Windows service
  "SC Game Tunnel" with one UAC prompt, downloads the tunnel component (sing-box) after a hash check and routes only the
  game server's addresses through it while the game runs; turning it off offers to remove the service.

License: MIT (`LICENSE`).

## Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org).

- Committers and reviewers: [TheMakaf](https://github.com/TheMakaf)
- Approvers: [TheMakaf](https://github.com/TheMakaf)

Releases are built from this repository by GitHub Actions (`.github/workflows/build.yml`); every signing request is
approved by hand.

Privacy: this program will not transfer any information to other networked systems unless specifically requested by the
user or the person installing or operating it. It downloads files from the server's websites and, when the game runs,
the game connects to the game server (through the tunnel only if the player turned it on).

Community: [Discord](https://discord.gg/83YkbJbwxx) · [Telegram](https://t.me/star_conflict_europe) · scservereurope@gmail.com

---

# Star Conflict Classic Launcher (RU)

Исходный код **SC Launcher**, лаунчера *Star Conflict Europe - Unofficial Server*
(некоммерческий сервер сообщества). Здесь лежит код, чтобы каждый мог проверить,
что он делает; файлы игры, которые он ставит, лежат в [star-conflict-classic-mods](https://github.com/TheMakaf/star-conflict-classic-mods).

**Скачать:** [SC-Launcher.exe](https://star-conflict-eu-server.mak17.workers.dev/launcher/SC-Launcher.exe)
(с [сайта сервера](https://star-conflict-eu-server.mak17.workers.dev/ru/)). Подпись кода: SignPath Foundation.

- `Program.cs`: весь лаунчер (C#, .NET Framework 4, один файл). Сборка: `BUILD.md`.
- Файлы клиента, которые он ставит в папку игры `data\`, лежат в отдельном репозитории
  [star-conflict-classic-mods](https://github.com/TheMakaf/star-conflict-classic-mods). Актуальный набор и SHA-256 хеши
  берутся из подписанного манифеста на сайте сервера, лаунчер сверяет каждый файл.
- `README_EN.txt` / `README_RU.txt`: инструкция. `launcher-config.ini`: необязательные настройки.

Нужна установленная через Steam игра Star Conflict. Лаунчер меняет только файлы из манифеста,
сохраняет оригиналы и возвращает их кнопкой «Удалить модификацию».

Лицензия: MIT (`LICENSE`). Подпись кода: бесплатно от SignPath.io, сертификат SignPath Foundation (подробности выше, в разделе Code signing policy).
