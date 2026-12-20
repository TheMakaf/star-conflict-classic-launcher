# SC Launcher: how to build

Requirements: Windows with .NET Framework 4.x (the C# compiler `csc.exe` ships with Windows; the .NET Framework 4.x SDK or Visual Studio Build Tools also work).

Run this in PowerShell from the project folder:

```powershell
$csc = 'C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe'
& $csc /nologo /target:winexe /platform:anycpu /optimize+ `
  /win32manifest:app.manifest /win32icon:star-conflict.ico `
  /resource:star-conflict-logo.png,SCLogo.png `
  /resource:star-conflict.ico,SCAppIcon.ico `
  /reference:System.dll /reference:System.Core.dll `
  /reference:System.Drawing.dll /reference:System.Windows.Forms.dll `
  /reference:System.Runtime.Serialization.dll `
  /reference:System.ServiceProcess.dll `
  /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll `
  /out:SC-Launcher.exe Program.cs
```

Tester build: add `/define:LAUNCHER_TEST`. The window title and the support report then show "TEST", and such a build updates itself to the released build of the same version. Build releases without this switch.

No original Star Conflict files are needed for the build.

---

# SC Launcher — сборка

Требования: Windows и установленный .NET Framework 4.x SDK/Visual Studio Build Tools.

Из каталога проекта выполните в PowerShell:

```powershell
$csc = 'C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe'
& $csc /nologo /target:winexe /platform:anycpu /optimize+ `
  /win32manifest:app.manifest /win32icon:star-conflict.ico `
  /resource:star-conflict-logo.png,SCLogo.png `
  /resource:star-conflict.ico,SCAppIcon.ico `
  /reference:System.dll /reference:System.Core.dll `
  /reference:System.Drawing.dll /reference:System.Windows.Forms.dll `
  /reference:System.Runtime.Serialization.dll `
  /reference:System.ServiceProcess.dll `
  /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll `
  /out:SC-Launcher.exe Program.cs
```

Сборка для тестеров: добавить `/define:LAUNCHER_TEST`. В заголовке окна и в отчёте для поддержки появится «TEST», такая сборка сама обновится до выпущенной той же версии. Релизную сборку делать без этого параметра.

Никакие оригинальные файлы Star Conflict для сборки не нужны.
