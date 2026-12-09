# Star Conflict Classic Launcher

Source code of **SC Launcher**, the launcher of *Star Conflict Europe - Unofficial Server*
(a non-commercial community server; the game servers were shut down by the developer in 2026).
Everything the launcher downloads to a player's PC is here, so anyone can see what it does.

- `Program.cs`: the whole launcher (C#, .NET Framework 4, one file). Build steps: `BUILD.md`.
- `mods/`: the client files it installs into the game's `data\` folder (login screen, avatars,
  corporation emblems, UI fixes, trade tax, Project Crystal). The live set and its SHA-256 hashes
  come from the signed manifest on the server's website; the launcher checks every file against it.
- `README_EN.txt` / `README_RU.txt`: how to use it. `launcher-config.ini`: optional settings.

The launcher needs an existing Steam installation of Star Conflict. It changes only the files listed
in the manifest, keeps the originals and restores them with "Remove modification".

Community: [Discord](https://discord.gg/83YkbJbwxx) · [Telegram](https://t.me/star_conflict_europe) · scservereurope@gmail.com

---

# Star Conflict Classic Launcher (RU)

Исходный код **SC Launcher**, лаунчера *Star Conflict Europe - Unofficial Server*
(некоммерческий сервер сообщества). Здесь лежит всё, что лаунчер скачивает на ПК игрока,
чтобы каждый мог проверить, что он делает.

- `Program.cs`: весь лаунчер (C#, .NET Framework 4, один файл). Сборка: `BUILD.md`.
- `mods/`: файлы клиента, которые он ставит в папку игры `data\` (экран входа, аватарки,
  эмблемы корпораций, исправления интерфейса, налог на торговлю, проект «Кристалл»). Актуальный
  набор и SHA-256 хеши берутся из подписанного манифеста на сайте сервера, лаунчер сверяет каждый файл.
- `README_EN.txt` / `README_RU.txt`: инструкция. `launcher-config.ini`: необязательные настройки.

Нужна установленная через Steam игра Star Conflict. Лаунчер меняет только файлы из манифеста,
сохраняет оригиналы и возвращает их кнопкой «Удалить модификацию».
