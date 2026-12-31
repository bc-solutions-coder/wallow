#!/bin/sh
# Run from the repository root in the local, CI and container builds.
set -eu
mkdir -p .docfx
dotnet package list --project api/Wallow.slnx --no-restore --format json --output-version 1 > .docfx/nuget.json
dotnet run --project scripts/docs-stack -- "$PWD"
