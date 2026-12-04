#!/bin/sh
# Установка ProLoot Tester для текущего пользователя (без root): SteamOS, Bazzite и другие Linux.
set -e
SRC="$(cd "$(dirname "$0")" && pwd)"
DEST="$HOME/.local/share/proloot-tester"
mkdir -p "$DEST" "$HOME/.local/share/applications" "$HOME/.local/share/icons/hicolor/256x256/apps"
cp "$SRC/ProLootTester" "$DEST/"
chmod +x "$DEST/ProLootTester"
cp "$SRC/proloot-tester.png" "$HOME/.local/share/icons/hicolor/256x256/apps/proloot-tester.png"
cat > "$HOME/.local/share/applications/proloot-tester.desktop" <<DESKTOP
[Desktop Entry]
Type=Application
Name=ProLoot Tester
Comment=Диагностика и тесты компьютера
Exec="$DEST/ProLootTester"
Icon=proloot-tester
Terminal=false
Categories=System;Utility;
DESKTOP
update-desktop-database "$HOME/.local/share/applications" 2>/dev/null || true
echo "ProLoot Tester установлен: $DEST"
echo "Ярлык появился в меню приложений (раздел «Системные» / «Утилиты»)."
