<!-- aifactory:start -->
## Submitting work to aiFactory

This project is registered with aiFactory as `atlasimage-win`.

- Check the Line first: `factory status` (don't queue duplicates)
- Submit work: `node ~/aiFactory/dist/cli.js add atlasimage-win "<request>"`
- Or backlog: append `- [ ] <request>` to `~/aiFactory/data/backlog/atlasimage-win.md`
- Dashboard: http://localhost:4400
- Rules: never edit factory files directly; don't leave uncommitted changes while jobs merge (or resolve with resolve-dirty if blocked)
- Guide: see `~/aiFactory/skills/aifactory/SKILL.md`

### Run a command

- Run something in this project's folder: inbox kind `run_command` with `"project": "atlasimage-win"` and exactly one of `command`, `script` or `ask` (plain English)
- The result file `data/inbox/done/<id>.result.json` carries the run id; read it with `factory run show <run-id>` and `factory run log <run-id>`
- Risky commands (sudo, deletes outside the folder, forced git, system changes, secrets) wait for the owner to approve; agents cannot approve runs

### Fix me

- When the owner asks for it, add the word fixme in square brackets anywhere in the request (`node ~/aiFactory/dist/cli.js add atlasimage-win "<request> [fixme]"`), or send `factory fixme <job-id> [on|off]` (inbox kind `fixme`)
- The Doctor then resolves and approves every stop on that job (at most 12 actions); deletions with no undo path, secrets and accounts, and money still stop for the owner; agent runs cannot send `fixme`
<!-- aifactory:end -->
