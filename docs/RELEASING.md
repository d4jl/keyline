# Releasing Keyline

Releases are created manually from a clean, tested `main` branch. GitHub Actions runs CI on pushes and pull requests, but it never publishes a release or touches signing certificates.

The version has one source of truth: `<Version>` in `Directory.Build.props`. `scripts/set-version.ps1` updates that and the assembly identity version in `src/AutoClicker.App/app.manifest`.

## Checklist

1. Make sure `main` is up to date and CI is green for the latest commit.
   ```powershell
   git switch main
   git pull --ff-only
   ```

2. Bump the version (use `MAJOR.MINOR.PATCH`).
   ```powershell
   ./scripts/set-version.ps1 1.0.1
   ```

3. Build and run all tests.
   ```powershell
   ./scripts/build.ps1
   ```

4. Publish the portable build. The default build is unsigned; see signing below if you have a certificate.
   ```powershell
   ./scripts/publish.ps1
   ```
   This replaces `artifacts\publish` with `Keyline.exe`, `README.md`, `THIRD-PARTY-NOTICES.md`, `licenses\`, and `docs\assets\`.

5. Package the zip and checksum.
   ```powershell
   ./scripts/package-release.ps1
   ```
   Outputs:
   - `artifacts\release\Keyline-1.0.1-win-x64.zip`
   - `artifacts\release\Keyline-1.0.1-win-x64.zip.sha256`

   The zip contains only `Keyline.exe`, `README.md`, `THIRD-PARTY-NOTICES.md`, `licenses\`, and `docs\`. Any local `data\` folder created by test runs is excluded.

6. Smoke-test `artifacts\publish\Keyline.exe`: start it, check the version on the executable's file properties, and verify the main tabs open with clean data.

7. Commit the version bump, tag it, and push.
   ```powershell
   git add Directory.Build.props src/AutoClicker.App/app.manifest
   git commit -m "Release v1.0.1"
   git tag -a v1.0.1 -m "Keyline 1.0.1"
   git push origin main
   git push origin v1.0.1
   ```

8. Create the GitHub Release manually, attaching both the zip and the checksum.
   ```powershell
   gh release create v1.0.1 `
     artifacts\release\Keyline-1.0.1-win-x64.zip `
     artifacts\release\Keyline-1.0.1-win-x64.zip.sha256 `
     --title "Keyline 1.0.1" `
     --generate-notes
   ```
   You can also do this from the GitHub Releases page and upload the same two files. `--generate-notes` creates notes from commits since the previous release; edit them on GitHub if needed.

## Code signing

Keep signing material on your machine. Never commit a certificate or password to the repository.

Recommended: import the certificate into your current-user certificate store and sign by thumbprint.

```powershell
$env:KEYLINE_SIGN_THUMBPRINT = 'ABCDEF...'
./scripts/publish.ps1
Remove-Item Env:KEYLINE_SIGN_THUMBPRINT
```

Alternatively, point `publish.ps1` at a PFX file:

```powershell
$env:KEYLINE_SIGN_PFX = 'C:\certs\keyline-codesign.pfx'
$env:KEYLINE_SIGN_PFX_PASSWORD = '...'
./scripts/publish.ps1
Remove-Item Env:KEYLINE_SIGN_PFX, Env:KEYLINE_SIGN_PFX_PASSWORD
```

Without a certificate `publish.ps1` still succeeds but warns that `Keyline.exe` is unsigned. A trusted OV/EV certificate is required for SmartScreen reputation; a self-signed certificate does not remove SmartScreen warnings.

## Release rules

- Never reuse a published tag or version. If a published build is wrong, fix it and ship the next patch version.
- Tag only a commit that passed CI and a local smoke test.
- Verify the checksum file matches the uploaded zip.
- If anything fails before the GitHub Release is published, delete the local tag/commit as needed, fix the issue, and re-run the checklist.
- If a build fails after tagging, prefer deleting the release/tag and issuing a new patch version over silently replacing assets.
