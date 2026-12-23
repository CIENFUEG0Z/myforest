#!/usr/bin/env bash
# Compila MyForest para Windows (x64, autocontenido: no requiere instalar .NET en el laptop) y
# arma publish/MyForest-windows.zip con la app y los scripts de instalación. Corre en Linux,
# macOS o Windows con el SDK de .NET 10. El instalador .exe lo arma GitHub Actions
# (.github/workflows/release.yml), porque Inno Setup sólo corre en Windows.
set -euo pipefail
cd "$(dirname "$0")/.."

dotnet test tests/MyForest.Core.Tests
rm -rf publish
dotnet publish src/MyForest.App -c Release -o publish/MyForest
cp scripts/instalar.ps1 scripts/configurar.ps1 scripts/desinstalar.ps1 publish/MyForest/
(cd publish && zip -qr MyForest-windows.zip MyForest)
echo "Listo: $(pwd)/publish/MyForest-windows.zip"
