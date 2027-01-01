[CmdletBinding()]
param([string]$Compiler="g++.exe")
$ErrorActionPreference="Stop"
$cc=(Get-Command $Compiler -CommandType Application).Source
if((& $cc -dumpmachine) -notmatch 'x86_64.*mingw'){throw "Use a Windows x64 MinGW toolchain"}
$src=Join-Path $PSScriptRoot 'die.cpp'
$dll=Join-Path $PSScriptRoot 'ChipLab.Volume.dll'
& $cc '-std=c++17' -O3 -Wall -Wextra -ffp-contract=off -shared -static -static-libgcc -static-libstdc++ -s $src -o $dll '-ld3d11' '-ldxgi' '-ld3dcompiler_47' '-ldxguid'
if($LASTEXITCODE -ne 0){throw "Direct3D renderer build failed"}
Get-FileHash -LiteralPath $src,$dll -Algorithm SHA256 | Select-Object Path,Hash
