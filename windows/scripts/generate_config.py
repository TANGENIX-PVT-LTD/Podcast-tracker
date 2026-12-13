"""Writes src/PodTrackio.Core/podtrackio.config.json from the macOS SupabaseClient.swift.

The Supabase URL and publishable anon key are read from the macOS source of truth at
build time, so the Windows tree never carries its own copy.
Usage: python scripts/generate_config.py <path to SupabaseClient.swift>
"""
import json
import pathlib
import re
import sys

source = pathlib.Path(sys.argv[1]).read_text(encoding="utf-8")
url = re.search(r'supabaseURL\s*=\s*URL\(string:\s*"([^"]+)"\)', source)
key = re.search(r'anonKey\s*=\s*"([^"]+)"', source)
if not url or not key:
    sys.exit("Could not find supabaseURL/anonKey in " + sys.argv[1])
target = pathlib.Path(__file__).resolve().parent.parent / "src" / "PodTrackio.Core" / "podtrackio.config.json"
target.write_text(json.dumps({"supabaseUrl": url.group(1), "supabaseAnonKey": key.group(1)}), encoding="utf-8")
print("Wrote", target)
