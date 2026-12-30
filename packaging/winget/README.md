# winget package

Prepared, **not submitted**. The files describe one release for `winget install Tort1k558.Volt`.

- For a new release: `python packaging/winget/fill.py 1.0.0-beta.30` (without a version: the newest). It fills in version, date, address and SHA-256, and stops when the checksum file and GitHub disagree.
- The workflow *Winget package* compares the files with the release, runs `winget validate`, installs, starts and uninstalls Volt.

## A copy of winget and the update inside Volt

winget keeps a checksum of every file. When Volt has replaced itself, winget refuses to remove or update it ("modified", tried with beta.28 on a server). So a copy that winget has installed, for one user or for everybody, does not replace itself: its notice shows `winget upgrade Tort1k558.Volt` (`Services/WingetCopy.cs`). While such a copy runs it keeps its files in use, because winget otherwise deletes everything but Volt.exe and then gives up. `tools/dev/winget-test.ps1` tries all of this with builds of the present code.

**Releases up to beta.30 do not know this yet.** Submit only a later one.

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
| Administrator rights | Not needed to install, so `ElevationRequirement` is not set. Volt normally asks for them when it starts; the very first start of a copy of winget shows the window without that question, so that a test with nobody at the screen is not held up. From the second start on it asks as everywhere. |
| Portable folder with several files | The labels `Portable-Archive` and `Zip-Binary` block until somebody has looked. The same form is accepted for LibreHardwareMonitor 0.9.6. `ArchiveBinariesDependOnPath` puts the folder itself on the PATH, so Volt finds its files. |
| Beta | No rule against it was found. winget sorts 1.0.0-beta.30 above beta.29 and 1.0.0 above both. Every beta needs its own pull request, so a submission makes more sense for 1.0. |
| Left behind | Uninstalling keeps `%LOCALAPPDATA%\Volt` with the recordings. |

Sources: [policies](https://github.com/microsoft/winget-pkgs/blob/master/doc/Policies.md), [validation](https://github.com/microsoft/winget-pkgs/blob/master/doc/Validation.md), [failures and labels](https://github.com/microsoft/winget-pkgs/blob/master/doc/ValidationFailureGuide.md), [authoring](https://github.com/microsoft/winget-pkgs/blob/master/doc/Authoring.md), read on 2026-12-30.

Schema 1.10.0 is used because winget 1.11 accepts it without a warning; with 1.12.0 it warns about the first line.
