# Publishing an update

1. Set the three-part version in `Directory.Build.props`.
2. Run `build.cmd` from a clean checkout of the commit you plan to tag.
3. In PowerShell 7 on the signing PC, run `./tools/Sign-Release.ps1`. It prints one HTML comment. Paste it on a separate line at the end of the release notes.
4. Use a tag like `v1.2.0`. Attach `out/SimpleFans.exe`, `out/SetUpSimpleFans.exe`, and `out/SimpleFans.Codex.exe` to the draft with their original names. Verify all three uploaded SHA-256 hashes against the local build. Publish it as the latest stable release.

The comment signs the version, filenames, sizes and SHA-256 digests of the app and installer. The optional Codex reader is a separate manual download. Rebuilds need a new signature. Keep the comment when editing release notes.

Windows holds the non-exportable signing key under the original publishing account. Only the public key is in this repo. Losing the private key means existing installations will need a manual upgrade to trust a new key.
