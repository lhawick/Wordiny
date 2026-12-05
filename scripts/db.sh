#!/usr/bin/env bash
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
export PGPASSFILE="$ROOT/.secrets/pgpass"
exec psql -h localhost -U agent_reader -d wordiny "$@"
