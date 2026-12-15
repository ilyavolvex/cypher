#!/bin/sh
# Regenerates the Swift reference fixtures used by the C# tests (macOS with Swift only).
#   swift-reference.json : DictationCore's answers over a fixed corpus (main.swift)
#   character tables     : printed by dump-characters.swift, turned into C# by gen-tables.cs
# The Mac sources are only read: they are compiled into a temporary folder.
set -e
here="$(cd "$(dirname "$0")" && pwd)"
mac="$here/../../../dictation-own/Sources/DictationCore"
repo="$here/../.."
work="$(mktemp -d)"
swiftc -swift-version 5 -O "$mac"/*.swift "$here/main.swift" -o "$work/reference"
"$work/reference" "$repo/tests/Cypher.Core.Tests/Fixtures/swift-reference.json"
swiftc -O "$here/dump-characters.swift" -o "$work/dump"
(cd "$work" && ./dump)
dotnet run "$here/gen-tables.cs" -- "$work" "$repo/src/Cypher.Core/SwiftCharacterTables.g.cs"
echo "done; temporary build in $work"
