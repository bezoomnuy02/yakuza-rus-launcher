#!/usr/bin/env bash
# Выпуск лаунчера: ./publish.sh [минимальная версия]
# Перед этим поднять Version в src/Core.cs и собрать (build.sh или build.cmd). Кладёт .exe и launcher.json в ветку release этого репозитория.
# Минимальную версию указывать, только если старые лаунчеры не смогут поставить новые сборки перевода.
set -euo pipefail
cd "$(dirname "$0")"; exe=$PWD/out/YakuzaRU-Launcher.exe
ver=$(sed -n 's/.*const string Version = "\([0-9.]*\)".*/\1/p' src/Core.cs); min=${1:-1.0.0}; [[ $ver =~ ^[0-9]+\.[0-9]+\.[0-9]+$ && $min =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]
python3 - "$exe" "$ver" <<'P' || { echo "out/ собран из другой версии: пересоберите"; exit 1; }
import sys;sys.exit(sys.argv[2].encode('utf-16le') not in open(sys.argv[1],'rb').read())
P
url=$(git remote get-url origin); d=$(mktemp -d); old=
if git ls-remote --exit-code "$url" refs/heads/release >/dev/null; then git clone -q --depth 1 -b release "$url" "$d"; old=$(sed -n 's/.*"version":"\([0-9.]*\)".*/\1/p' "$d/launcher.json"); else git init -q "$d"; git -C "$d" remote add origin "$url"; fi
[ "$old" != "$ver" ] && [ "$(printf '%s\n' "$old" "$ver" | sort -V | tail -1)" = "$ver" ] || { echo "На GitHub уже $old, поднимите Version"; exit 1; }
cd "$d"; rm -f ./*.exe; f=YakuzaRU-Launcher-$ver.exe; cp "$exe" "$f"; h=$(sha256sum "$f" | cut -c1-64)
printf '{"version":"%s","file":"%s","sha256":"%s","min":"%s"}\n' "$ver" "$f" "$h" "$min" > launcher.json
printf '# Лаунчер %s\n\n[Скачать %s](%s?raw=true)\n\nSHA-256: `%s`\n' "$ver" "$f" "$f" "$h" > README.md
git checkout -q --orphan fresh; git add -A; git commit -qm "launcher $ver"; git push -q --force origin fresh:release; echo "OK launcher $ver"
