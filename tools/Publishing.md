# Publishing an update

1. Set the three-part version in `Directory.Build.props`. Add `docs/releases/<version>.md` using the same number without the `v`. Use `## ` headings and plain `- ` bullets, one change per line. Include only the sections that apply from `UI & HUD`, `Systems` and `Bug Fixes`. SimpleFans bundles these files for the Patch notes page.
2. Run `build.cmd` from a clean checkout of the commit you plan to tag.
3. In PowerShell 7 on the signing PC, run `./tools/Sign-Release.ps1 -WithNotes > out/release.md`. Use that file as the GitHub release body. It contains the same notes shown in the app and a signature comment on the last line.
4. Use a tag like `v1.2.0`. Attach `out/SimpleFans.exe` and `out/SetUpSimpleFans.exe` to the draft with their original names. Verify both uploaded SHA-256 hashes against the local build. Publish it as the latest stable release.

The comment signs the version, filenames, sizes and SHA-256 digests of the app and installer. Both files include the Codex reader built in `out/Codex`. Rebuilds need a new signature. Keep the comment when editing release notes.

Windows holds the non-exportable signing key under the original publishing account. Only the public key is in this repo. Losing the private key means existing installations will need a manual upgrade to trust a new key.
