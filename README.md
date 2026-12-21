# Star Conflict Classic Launcher

Source code of **SC Launcher**, the launcher of *Star Conflict Europe - Unofficial Server*
(a non-commercial community server; the game servers were shut down by the developer in 2026).
The code is here so anyone can see what it does; the game files it installs are in
[star-conflict-classic-mods](https://github.com/TheMakaf/star-conflict-classic-mods).

**Download:** [SC-Launcher.exe](https://star-conflict-eu-server.mak17.workers.dev/launcher/SC-Launcher.exe)
(from the [server's website](https://star-conflict-eu-server.mak17.workers.dev/)).
The exe has no digital signature, so Windows may say "Unknown publisher"; its SHA-256 is on the website.

- `Program.cs`: the whole launcher (C#, .NET Framework 4, one file). Build steps: `BUILD.md`.
- The client files it installs into the game's `data\` folder (login screen, avatars, corporation emblems,
  UI fixes, trade tax, Project Crystal) live in [star-conflict-classic-mods](https://github.com/TheMakaf/star-conflict-classic-mods).
  The live set and its SHA-256 hashes come from the signed manifest on the server's website; the launcher checks every file.
- `README_EN.txt` / `README_RU.txt`: how to use it. `launcher-config.ini`: optional settings.

The launcher needs an existing Steam installation of Star Conflict. It changes only the files listed
in the manifest, keeps the originals and restores them with "Remove modification".

What it does on a player's PC:
- downloads the mod manifest, the listed files and the news from the server's websites and checks every file by SHA-256;
- for players whose ISP blocks the server: starts and stops the Windows service of
  [SC-Tunnel](https://github.com/TheMakaf/star-conflict-classic-tunnel), a separate program, if the player installed it. The
  launcher itself installs no services and never asks for administrator rights.

License: MIT (`LICENSE`).

Privacy: the launcher only downloads files from the server's websites. In the game, the login screen it installs tells the
game server which version of the client files the player has.

Community: [Discord](https://discord.gg/83YkbJbwxx) · [Telegram](https://t.me/star_conflict_europe) · scservereurope@gmail.com

---

# Star Conflict Classic Launcher (RU)

Исходный код **SC Launcher**, лаунчера *Star Conflict Europe - Unofficial Server*
(некоммерческий сервер сообщества). Здесь лежит код, чтобы каждый мог проверить,
что он делает; файлы игры, которые он ставит, лежат в [star-conflict-classic-mods](https://github.com/TheMakaf/star-conflict-classic-mods).

**Скачать:** [SC-Launcher.exe](https://star-conflict-eu-server.mak17.workers.dev/launcher/SC-Launcher.exe)
(с [сайта сервера](https://star-conflict-eu-server.mak17.workers.dev/ru/)). У exe нет цифровой
подписи, поэтому Windows может написать «Неизвестный издатель»; SHA-256 указан на сайте.

- `Program.cs`: весь лаунчер (C#, .NET Framework 4, один файл). Сборка: `BUILD.md`.
- Файлы клиента, которые он ставит в папку игры `data\`, лежат в отдельном репозитории
  [star-conflict-classic-mods](https://github.com/TheMakaf/star-conflict-classic-mods). Актуальный набор и SHA-256 хеши
  берутся из подписанного манифеста на сайте сервера, лаунчер сверяет каждый файл.
- `README_EN.txt` / `README_RU.txt`: инструкция. `launcher-config.ini`: необязательные настройки.

Нужна установленная через Steam игра Star Conflict. Лаунчер меняет только файлы из манифеста,
сохраняет оригиналы и возвращает их кнопкой «Удалить модификацию».

Лицензия: MIT (`LICENSE`).
