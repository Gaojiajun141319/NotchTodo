#!/usr/bin/env bash
# NotchTodo 刘海便签 — 一键打包（Git Bash）
#
#   bash installer/build.sh [项目根目录] [输出目录]
#
#   项目根目录  含 NotchTodo.csproj 的文件夹，默认 installer/../NotchTodo
#   输出目录    安装包和便携版 zip 放在这里，默认 installer/../dist
#   版本号      默认读取 csproj 里的 <Version>，也可以用环境变量 VERSION=1.0.1 覆盖
#
# 产物：dist/NotchTodo-Setup-<版本>.exe 和 dist/NotchTodo-<版本>-portable.zip
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT="$(cd "${1:-$HERE/../NotchTodo}" && pwd)"
DIST="${2:-$HERE/../dist}"
DOCS="$HERE/../docs"
ISCC="${ISCC:-H:/devtools/InnoSetup6/ISCC.exe}"

source H:/devtools/env.sh

CSPROJ="$ROOT/NotchTodo.csproj"
[ -f "$CSPROJ" ] || { echo "找不到 $CSPROJ" >&2; exit 1; }
[ -f "$ISCC" ] || { echo "找不到 Inno Setup 编译器：$ISCC" >&2; exit 1; }

VERSION="${VERSION:-$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$CSPROJ" | head -n1)}"
VERSION="${VERSION:-1.0.0}"
PUBLISH="$ROOT/bin/Release/publish"
mkdir -p "$DIST"
DIST="$(cd "$DIST" && pwd)"

echo "==> NotchTodo $VERSION"
echo "    项目：$ROOT"
echo "    输出：$DIST"

# 1. Release 构建到 publish（先清空，避免旧文件混进安装包）
rm -rf "$PUBLISH"
dotnet build "$CSPROJ" -c Release -o "$PUBLISH" -nologo -v minimal

# 2. 文档：复制到 publish/docs，并加 UTF-8 BOM（老版本记事本靠它识别中文）
mkdir -p "$PUBLISH/docs"
for f in "$DOCS"/*.md; do
    out="$PUBLISH/docs/$(basename "$f")"
    if [ "$(head -c 3 "$f" | od -An -tx1 | tr -d ' ')" = "efbbbf" ]; then
        cp "$f" "$out"
    else
        { printf '\xEF\xBB\xBF'; cat "$f"; } > "$out"
    fi
done

# 3. 去掉不该发布的东西
rm -rf "$PUBLISH/data"
find "$PUBLISH" \( -name '*.pdb' -o -name '*.log' \) -delete

# 4. 安装包（ISCC 是 Windows 程序，路径转成 Windows 形式；MSYS_NO_PATHCONV 防止 /D /O 被改写）
winpath() { cygpath -w "$1"; }
MSYS_NO_PATHCONV=1 MSYS2_ARG_CONV_EXCL='*' "$ISCC" /Q \
    "/DAppVersion=$VERSION" \
    "/DProjectDir=$(winpath "$ROOT")" \
    "/DSourceDir=$(winpath "$PUBLISH")" \
    "/DDocsDir=$(winpath "$PUBLISH/docs")" \
    "/O$(winpath "$DIST")" \
    "$(winpath "$HERE/NotchTodo.iss")"

# 5. 便携版 zip（内容与安装包相同，解压即用；数据存在程序旁边的 data 文件夹）
#    用 .NET ZipArchive 逐个写入：路径用正斜杠、中文文件名按 UTF-8 标记，各种解压软件都认
ZIP="$DIST/NotchTodo-$VERSION-portable.zip"
rm -f "$ZIP"
NT_SRC="$(winpath "$PUBLISH")" NT_ZIP="$(winpath "$ZIP")" powershell -NoProfile -NonInteractive -Command '
    $ErrorActionPreference = "Stop"
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $src = $env:NT_SRC.TrimEnd("\")
    $zip = [IO.Compression.ZipFile]::Open($env:NT_ZIP, "Create")
    try {
        Get-ChildItem -LiteralPath $src -Recurse -Force | Where-Object { -not $_.PSIsContainer } | ForEach-Object {
            $rel = "NotchTodo/" + $_.FullName.Substring($src.Length + 1).Replace("\", "/")
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $_.FullName, $rel, "Optimal")
        }
    } finally { $zip.Dispose() }
'

echo
echo "完成："
ls -l "$DIST/NotchTodo-Setup-$VERSION.exe" "$ZIP"
