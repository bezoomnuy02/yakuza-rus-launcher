#!/usr/bin/env bash
# Тесты ядра: ./run.sh [настоящие архивы сборок]. Нужны mono-devel, xorriso, python3 и 15 ГБ в /tmp.
set -euo pipefail; cd "$(dirname "$0")/.."; T=/tmp/yt; export LC_ALL=C.UTF-8
mcs -langversion:5 -nowarn:0219 -r:System.Core,System.Web.Extensions,System.IO.Compression,System.IO.Compression.FileSystem -out:/tmp/test.exe src/Delta.cs src/Fast.cs src/Core.cs test/Test.cs
python3 test/make.py $T --big; mkdir -p $T/builds/launcher
echo '{"version":"1.0.1","file":"YakuzaRU-Launcher-1.0.1.exe","sha256":"'$(printf x|sha256sum|cut -c1-64)'","min":"1.0.0"}' > $T/builds/launcher/launcher.json
python3 -m http.server 8123 -d $T/builds >/dev/null 2>&1 & H=$!; trap "kill $H" EXIT; sleep 1
env -u HTTPS_PROXY -u HTTP_PROXY -u http_proxy -u https_proxy mono /tmp/test.exe $T http://127.0.0.1:8123/ src/games/y12.json "$@"
