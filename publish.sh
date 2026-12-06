#!/bin/bash
dotnet clean CoreChess.sln -c Release
dotnet publish CoreChess.sln -c Release -r win-x64 -p:PublishAot=true -p:DebugType=None -p:DebugSymbols=false -p:StripSymbols=true -o ./dist/linux-x64
cp CoreChess/Lib/Bass/linux-x64/libbass.so dist/linux-x64/
cp icon.png dist/linux-x64/corechess.png
