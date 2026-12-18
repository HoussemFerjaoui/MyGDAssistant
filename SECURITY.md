# Safety and privacy

MyGDAssistant is an unofficial single-player Windows utility. It is unsigned.
Review the matching source, keep Windows security protections enabled and
verify the package checksum before use. A checksum alone cannot establish who
built the program.

## Before connecting

- Back up your character and shared stash separately. Test changes on a
  disposable character. Item spawning, travel and edits can affect progress
  that the game saves. Disconnecting does not roll back changes.
- Use a supported game build. The app loads its companion DLL into the game
  process and uses local communication channels. If a compatibility check
  fails, leave that feature off. Do not use this tool in multiplayer.
- Keep the complete package in a user-controlled folder. After an upgrade,
  restart Grim Dawn to avoid reusing an older bridge. Do not mix DLLs.

## Your data

Settings, bookmarks and generated data use the existing local application
data directory for compatibility. The app reads installed game archives.
The optional stdio MCP server can expose character and save information to
your chosen client. Its additional permissions include notes, screenshots
and game input. Enable only the capabilities you need. Review what your
client transmits before connecting a remote model.

Never upload saves, local catalogs, client configuration files, backups,
screenshots with personal information, tokens or raw logs to an issue.
Use a fictional character and a minimal reproduction. If a credential
was shared, revoke or rotate it at its issuer.

## Reporting

For a security issue, use GitHub's private vulnerability reporting option
if enabled, or ask the maintainer for a private channel without posting
sensitive details. Include the app version, game version and affected
feature. Share only a minimal, sanitized reproduction.
