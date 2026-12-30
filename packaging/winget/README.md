# winget package

Prepared, **not submitted**. The files describe one release for `winget install Tort1k558.Volt`.

- For a new release: `python packaging/winget/fill.py 1.0.0-beta.30` (without a version: the newest). It fills in version, date, address and SHA-256, and stops when the checksum file and GitHub disagree.
- The workflow *Winget package* compares the files with the release, runs `winget validate`, installs, starts and uninstalls Volt.

## Solve this first

**Volt updates itself, and winget does not know.** After the program file has changed, `winget uninstall` refuses: "Unable to remove Portable package as it has been modified" (tried on Windows Server 2025, winget 1.11). An upgrade begins with the same removal, so expect it to fail too. A copy that lies in `Microsoft\WinGet\Packages` should therefore point to `winget upgrade` instead of offering its own update.

## What microsoft/winget-pkgs asks for

- A pull request with one version of one package, in `manifests/t/Tort1k558/Volt/<version>/`, at least the files version, installer and default language. Only the `.yaml` files, not this one or the script.
- The Contributor License Agreement of Microsoft, signed by whoever submits.
- An address that belongs to this one version, comes from the publisher and can be found on the publisher's page.
- An installation without questions, by a user without administrator rights. This one is: winget unpacks the ZIP into the user's folder.
- Automatic checks (address, several virus scanners, installation, start of the program), then the approval of a moderator. New packages are looked at more closely.

## What could stop it

| Point | What is known |
|---|---|
| Not signed | The rules read here do not demand a signature. But winget keeps the mark "from the internet", and Windows asks "The publisher could not be verified" at the start (seen on the server). A finding of the virus scan cannot be waived by anybody, and our guess is that an unsigned program that reads drives directly is more likely to get one. |
| Administrator rights | Not needed to install, so `ElevationRequirement` is not set. Volt asks for them at its first start. The test starts the program without them; if it stumbles over the question, the label `Validation-Executable-Error` needs an administrator of the repository. |
| Portable folder with several files | The labels `Portable-Archive` and `Zip-Binary` block until somebody has looked. The same form is accepted for LibreHardwareMonitor 0.9.6. `ArchiveBinariesDependOnPath` puts the folder itself on the PATH, so Volt finds its files. |
| Beta | No rule against it was found. winget sorts 1.0.0-beta.30 above beta.29 and 1.0.0 above both. Every beta needs its own pull request, so a submission makes more sense for 1.0. |
| Left behind | Uninstalling keeps `%LOCALAPPDATA%\Volt` with the recordings. |

Sources: [policies](https://github.com/microsoft/winget-pkgs/blob/master/doc/Policies.md), [validation](https://github.com/microsoft/winget-pkgs/blob/master/doc/Validation.md), [failures and labels](https://github.com/microsoft/winget-pkgs/blob/master/doc/ValidationFailureGuide.md), [authoring](https://github.com/microsoft/winget-pkgs/blob/master/doc/Authoring.md), read on 2026-12-30.

Schema 1.10.0 is used because winget 1.11 accepts it without a warning; with 1.12.0 it warns about the first line.
