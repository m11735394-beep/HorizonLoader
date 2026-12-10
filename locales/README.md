# HorizonLoader cloud language packs

The language catalog is published in `index.json`. Each entry points to one JSON package using the same `code` and `translations` schema used by the launcher and the in-game overlay.

The ten embedded languages (uk, en, es, pt, de, fr, pl, tr, zh and ja) contain the current built-in translations. Other locale files currently use English fallback values while preserving the full key set, so they can be completed incrementally without changing the client format. Keep every key present when contributing translations.
