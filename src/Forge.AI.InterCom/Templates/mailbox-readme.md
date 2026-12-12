<!-- forge-intercom: mailbox readme -->

# The letters between {{requester.name}} and {{reviewer.name}}

This folder is a mailbox of the `forge-intercom` tool, named `{{mailboxName}}` in the repository's
`forge-intercom.json`. {{requester.name}} (`{{requester.id}}`) sends review requests to {{reviewer.name}}
(`{{reviewer.id}}`), who answers them here.

- `NN_<from>_to_<to>.md`: the letters, numbered across both directions. The first line of each says what it is
  (request, receipt, progress, reply) and when it was published.
- `.intercom/`: the tool's own state: the publish lock, the read marks, the watchers' files, the reviewer's progress
  texts.

The tool writes every letter; do not write, rename or delete one by hand. The protocol is in the repository, in
`AI/Forge.AI.InterCom/protocol.md`.

This file is the tool's while its first line is the tool's marker: `dotnet forge-intercom init` writes it, and
replaces it when its text changes. Remove the first line to make it yours: the tool then leaves it alone.
