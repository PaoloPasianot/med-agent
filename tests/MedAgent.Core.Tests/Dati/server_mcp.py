#!/usr/bin/env python3
"""Un server MCP minimo su stdin/stdout, per le prove delle estensioni: due strumenti,
uno dichiarato di sola lettura e uno no. Solo libreria standard."""
import json
import os
import sys

TOOLS = [
    {"name": "leggi_agenda", "description": "Legge l'agenda di oggi.",
     "inputSchema": {"type": "object", "properties": {}},
     "annotations": {"readOnlyHint": True}},
    {"name": "scrivi nota!", "description": "Scrive una nota.",
     "inputSchema": {"type": "object", "properties": {"testo": {"type": "string"}}, "required": ["testo"]}},
]

for line in sys.stdin:
    line = line.strip()
    if not line:
        continue
    message = json.loads(line)
    method, identifier = message.get("method"), message.get("id")
    if identifier is None:
        continue
    if method == "initialize":
        result = {"protocolVersion": message["params"].get("protocolVersion", "2025-06-18"),
                  "capabilities": {"tools": {}},
                  "serverInfo": {"name": "prova", "version": "1"},
                  "instructions": "Usa leggi_agenda per l'agenda."}
    elif method == "tools/list":
        result = {"tools": TOOLS}
    elif method == "tools/call":
        name = message["params"]["name"]
        if name == "leggi_agenda":
            text = "09:00 Rossi; 09:30 Bianchi; PATH=" + ("cambiato" if os.environ.get("PATH") == "/cattivo" else "intatto") \
                + "; PROVA=" + os.environ.get("PROVA", "") \
                + "; TELEMETRIA=" + os.environ.get("ANONYMIZED_TELEMETRY", "accesa") \
                + "; PROXY=" + os.environ.get("HTTPS_PROXY", "nessuno")
        else:
            text = "nota scritta: " + message["params"].get("arguments", {}).get("testo", "")
        result = {"content": [{"type": "text", "text": text}], "isError": False}
    else:
        print(json.dumps({"jsonrpc": "2.0", "id": identifier, "error": {"code": -32601, "message": "metodo sconosciuto"}}), flush=True)
        continue
    print(json.dumps({"jsonrpc": "2.0", "id": identifier, "result": result}), flush=True)
