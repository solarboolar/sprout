# Sprout

A Windows tray companion whose mood shows how your PC is doing, built with
Claude Code.

| File | What it's for |
|---|---|
| `../CLAUDE.md` | The project brief, in the top folder. Claude Code reads it automatically in every chat: stack, layout, hard rules. |
| `docs/PLAN.md` | Every part of the app: what it does, which Windows APIs it uses, and when it's done. |
| `docs/PROJECT.md` | Running the build as a Claude Project: phases, six parallel threads, what to paste. |
| `docs/PROMPTS.md` | One ready-to-paste prompt per part, for local sessions. |
| `docs/REA.md` | Where REA fits in this project, with prompts. |

## Layout

```
D:\Projects\Sprout\
  CLAUDE.md    # project brief (read automatically)
  plan\        # this README and docs\
  work\        # all the code (created by Prompt 0)
```

## Getting started

The foundation (Prompt 0) is done: `work/` builds and its tests pass.

- **With a Claude Project:** follow `docs/PROJECT.md`.
- **Without one:** open a Claude Code session in `D:\Projects\Sprout` and continue
  from Prompt 1 in `docs/PROMPTS.md`, one prompt per chat.

"Sprout" is a placeholder name. Rename it before Prompt 0 if you like (tell
Claude the new name and it will update the docs).
