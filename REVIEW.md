# Review instructions

Each rule below comes from this repo's docs or code. A break of one blocks the
merge, so report it as important even when the code works and the tests pass.

- **No unverified app update is installed.** `SelfUpdater.Fetch()` checks
  `SHA256SUMS.sig` against the pinned key, then `manifest.json` against the
  sums, and `Run()` checks the new exe before it touches the installed one.
  Report a weaker or skipped check, a use of downloaded data before its check, a
  new exception like the one for `dev` builds, and a changed key in
  `ReleaseKey.cs` or `release-key.pub`.
- **Update changes carry failure tests.** A change to how `SelfUpdater.cs` or
  `ReleaseKey.cs` fetches, checks or installs needs a test in `tools/Tests` of
  the failure it could cause. A change to wording only does not.
- **`updaterVersion` is compared by equality.** It is a tree hash and has no
  order. Report any "newer than" comparison of it.
- **An older release is never installed.** `Run()` refuses a tag lower than
  `highest_release`, because every old release is validly signed. Report a way
  round it, code that lowers the stored tag, and a failure to store it that
  stops an update.
- **The app always says which version it is.** The version stays in the subtitle
  under the window title and in the `--- silent update check (<version>) ---`
  log line. Report a change that drops or moves either.
- **The Ollama check never stops an update.** `OllamaPinNotice` only tells the
  user. Report a way for it to throw, wait without a limit, elevate, download or
  install.
- **`VERSION` belongs to the release workflow.** Only its `release-bump/<tag>`
  PR changes it, apart from a deliberate major or minor bump that the PR
  explains.
- **The PR says "touches update flow: yes" or "no".** Report a missing or wrong
  answer when you can read the PR's description. PRs that a bot opened are
  exempt.
