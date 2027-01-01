# Publishing an update

Choose the next version from the latest published release.

- For a small update, increase the last number by one. `1.6.0` becomes `1.6.1`, then `1.6.2`.
- For a major update, increase the middle number by one and reset the last number to zero. Both `1.6.0` and `1.6.2` become `1.7.0`.

1. Set the three-part version in `Directory.Build.props`. Add `docs/releases/<version>.md` using the same number without the `v`. Use `## ` headings and plain `- ` bullets, one change per line. Include only the sections that apply from `UI & HUD`, `Systems` and `Bug Fixes`. SimpleFans bundles these files for the Patch notes page.
2. Run `build.cmd` from a clean checkout of the commit you plan to tag.
3. In PowerShell 7 on the signing PC, run `./tools/Sign-Release.ps1 -WithNotes > out/release.md`. Use that file as the GitHub release body. It contains the same notes shown in the app and a signature comment on the last line.
4. Use a tag like `v1.2.0`. Attach `out/SimpleFans.exe` and `out/SetUpSimpleFans.exe` to the draft with their original names. Verify both uploaded SHA-256 hashes against the local build. Publish it as the latest stable release.

The comment signs the version, filenames, sizes and SHA-256 digests of the app and installer. Both files include the SF MCP reader built in `out/Codex`. Rebuilds need a new signature. Keep the comment when editing release notes.

Windows holds the non-exportable signing key under the original publishing account. Only the public key is in this repo. Losing the private key means existing installations will need a manual upgrade to trust a new key.
