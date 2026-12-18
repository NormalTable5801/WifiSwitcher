#!/usr/bin/env bash
set -euo pipefail

cd "$(dirname "$0")"

export DOTNET_CLI_TELEMETRY_OPTOUT=1

if ! command -v dotnet >/dev/null 2>&1 && [ -x "$HOME/.dotnet/dotnet" ]; then
  export DOTNET_ROOT="$HOME/.dotnet"
  export PATH="$HOME/.dotnet:$PATH"
fi

rm -rf dist/win-x64

dotnet publish WifiSwitcher.csproj \
  -c Release \
  -r win-x64 \
  --self-contained false \
  -p:PublishSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:PublishTrimmed=false \
  -p:DebugType=None \
  -p:DebugSymbols=false \
  -o dist/win-x64

# 框架依赖单文件：不打包 .NET 运行时，需要目标电脑已安装 .NET 10 运行时。
# 发布目录里的原生 .pdb 调试符号对运行无影响，删掉以减小打包体积。
rm -f dist/win-x64/*.pdb

ls -lh dist/win-x64/WifiSwitcher.exe
file dist/win-x64/WifiSwitcher.exe