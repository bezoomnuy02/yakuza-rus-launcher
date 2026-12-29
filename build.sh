#!/usr/bin/env bash
# Сборка лаунчера в Linux/WSL: нужен пакет mono-devel. В Windows то же самое делает build.cmd.
set -euo pipefail; cd "$(dirname "$0")"; mkdir -p out
# Только эталонные сборки .NET Framework 4.5.2 (4.8 их понимает): в обычных библиотеках Mono есть методы, которых нет в Windows.
A=/usr/lib/mono/4.5.2-api
mcs -nostdlib -noconfig -lib:$A -r:$A/mscorlib.dll,$A/System.dll -langversion:5 -optimize+ -target:winexe -platform:x64 -win32icon:src/launcher.ico -resource:src/dragon.jpg,dragon.jpg $(for g in src/games/*.json; do echo -resource:$g,game.$(basename $g); done) \
 -r:System.Core,System.Web.Extensions,System.IO.Compression,System.IO.Compression.FileSystem,System.Windows.Forms,System.Drawing -out:out/YakuzaRU-Launcher.exe src/Delta.cs src/Fast.cs src/Core.cs src/Ui.cs
ls -l out/YakuzaRU-Launcher.exe
