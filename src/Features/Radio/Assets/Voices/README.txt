Chatter voice library (chatter-2026-11-29)

Script: ../Packs/*.chatter, one pack per net (awacs, tower, command, ground, wing, wing.ops, allied, enemy, asks).
Military brevity and ATC phraseology only. `{...}` spans are subtitle only (names, titles, types); the speakable
tokens <bra> <clock> <n> <runway> are spoken from the speaker voice's word bank.

production.json (v2) is the recording manifest, generated from the packs:
- cast: role -> ElevenLabs voice id, name, folder, net, character / personas. Personas pick a voice, not words.
- lines: one entry per recorded fragment. id = FNV-1a 32 of "event|who|fragment" (8 hex), the same hash as
  Core.Math.Deterministic.HashString. A line without speakable tokens is one fragment whose id is the line id;
  a line with tokens is split at each token, and punctuation-only pieces are not recorded. Exchange steps use
  "exchange id|step index|text". Each fragment is recorded by every role in `roles`, `takes` (2) takes, with
  one eleven_v4 audio tag in `prompt`.
- words: per-role word bank, one take each, file word-<word>.ogg.
- sfx: radio key-up / squelch tail families, hiss loop and the combat / naval beds (eleven_text_to_sound_v3).
- budget: characters to record, kept under 52000 of the ~60k credit budget.

generations.json is the generation log: `effects` holds the provenance (id, take, generation id) of every shipped
radio SFX; nomodkit SfxClipTests requires it and Build-ChatterVoices.py appends to it.

Folders: <role>/ with pack.txt (net, character, persona) and <fragment id>-take-<n>.ogg plus word-<word>.ogg,
mono 22050 Hz OGG Vorbis, recorded dry: radio band-pass, static and beds are applied at runtime per channel bus.

Build and check with nomodkit mods/boscalisummer/tools/Build-ChatterVoices.py (decode, trim, normalise to about
-18 LUFS, encode OGG; --verify checks every fragment and word against this manifest and the packs).
The user auditions the cast before any generation.
