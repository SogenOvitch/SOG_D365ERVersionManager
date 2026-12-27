# D365ERVersionManager

A desktop tool to move **Electronic Reporting (ER) configurations between Dynamics 365 Finance & Operations
environments**: list the configurations of all your clients' environments in one window, download any version as XML,
compare it with the one of another environment, and import a set of them in the right order.

In D365, that is one export at a time, one browser tab per environment, and an import that fails because the model had to
go before the format.

---

## Demo

**Every environment, one window.** The configurations as the tree they are, with every version of each. Tick what you need.

![The configurations of an environment, with the versions of a format](screenshots/configurations.png)

**Know what an import will do before it does it.** The versions ticked elsewhere, in the order to import them: what is
ready, what is already there, what D365 would refuse and why, and the draft it would delete.

![Six versions checked against the test environment before an import](screenshots/import.png)

**Production is locked** until you say otherwise, environment by environment.

![The connection page of a production environment](screenshots/connection.png)

---

## Table of contents

- [Features](#features)
- [Requirements](#requirements)
- [Installation](#installation)
  - [1. The tool](#1-the-tool)
  - [2. The SOG_ER model, in each environment](#2-the-sog_er-model-in-each-environment)
  - [3. The companion tools (optional)](#3-the-companion-tools-optional)
  - [Update or uninstall](#update-or-uninstall)
  - [Build from the source](#build-from-the-source)
- [Using the tool](#using-the-tool)
  - [Add a client and its environments](#add-a-client-and-its-environments)
  - [Sign in](#sign-in)
  - [List the configurations](#list-the-configurations)
  - [Download, analyze, compare](#download-analyze-compare)
  - [Import](#import)
- [Files and settings](#files-and-settings)
- [How it works](#how-it-works)
- [Limitations](#limitations)
- [Troubleshooting](#troubleshooting)
- [License](#license)

---

## Features

- **Clients and environments** in one list, one sign-in per client.
- **Sync**: the configurations and versions of an environment, kept on disk so they are there at the next start.
- **Filters** applied by D365 itself, with the syntax of its own filters: `SEPA*`, `!Draft`, `10..20`.
- **Download** of any completed or shared version, as the *Export as XML file* button of D365 writes it.
- **Analyze** a model, a mapping and a format in [D365ERAnalyzer](https://github.com/SogenOvitch/SOG_D365ERAnalyzer), and
  **Compare** two versions, also of two environments, in [D365ERDiffTool](https://github.com/SogenOvitch/SOG_D365ERDiffTool).
- **Import** of several versions at once: models, then model mappings, then formats, and always parents before children.
- **Checked before it is sent**: missing parents and prerequisites, versions already there, drafts that would be deleted.

## Requirements

| Where | What |
|---|---|
| Your computer | Windows 10 or 11, 64-bit. The tool brings its own .NET runtime |
| Each environment | The [SOG_ER model](#2-the-sog_er-model-in-each-environment), and a D365 user with its role |
| To build the model | A development environment (devbox) |

## Installation

### 1. The tool

There is no installer, and nothing is written to the registry.

1. Download `D365ERVersionManager-<version>.zip` from the
   [latest release](https://github.com/SogenOvitch/SOG_D365ERVersionManager/releases/latest).
2. Before extracting, right-click the zip, *Properties*, tick **Unblock**, *OK*. Otherwise Windows may refuse to run the
   scripts of step 2.
3. Extract it where you like, for example in `C:\Tools`, and start `D365ERVersionManager.exe`. It is not signed: if Windows
   SmartScreen stops it, choose *More info*, then *Run anyway*.

### 2. The SOG_ER model, in each environment

The tool talks to a small X++ model, SOG_ER: one service that lists, exports and imports configurations through the
standard ER classes. It changes no standard object and adds no table.

**On a devbox**, in PowerShell as administrator, from the folder of the tool:

```powershell
.\xpp\install-SOG_ER.ps1 -Mode Copy
iisreset
```

The script copies the model into the packages folder and compiles it. A *System administrator* can use it at once; for
the [role](#2-the-sog_er-model-in-each-environment) of the other users, synchronize the database from Visual Studio. Without
`-Mode Copy` it links the packages folder to this one instead, for changing the X++ code: do not move the folder afterwards.

**On a sandbox or production environment**, SOG_ER goes in a deployable package, like any other model:

- add it to your own build pipeline (the source is in `xpp\SOG_ER`), which is what Microsoft recommends for production;
- or make the package on a devbox: `.\xpp\package-SOG_ER.ps1 -Output C:\Temp`. It has to be on the same platform version as
  the environment, or an earlier one: the name of the package says which. The same script writes an `.axmodel` file.

**Then give the rights** to the users who need them. A *System administrator* has them already. The others need both:

- the role *ER configuration manager by service* (`SOG_ERConfigurationManager`), or one of its duties in a role of yours;
- the standard rights to export and import configurations in D365, for example the role *Electronic reporting developer*. The
  service refuses what the user may not do in the *Configurations* page.

| Duty | Lets a user |
|---|---|
| *List and export ER configurations by service* (`SOG_ERConfigurationExport`) | list and download |
| *Import ER configurations by service* (`SOG_ERConfigurationImport`) | import |

### 3. The companion tools (optional)

**Analyze** and **Compare** open [D365ERAnalyzer](https://github.com/SogenOvitch/SOG_D365ERAnalyzer) and
[D365ERDiffTool](https://github.com/SogenOvitch/SOG_D365ERDiffTool). Put their `.exe`, or shortcuts to them, beside
`D365ERVersionManager.exe`, or beside the shortcut you start it from.

### Update or uninstall

- **Update**: close the tool, delete its folder and extract the new zip in its place. Clients and downloads are
  [kept elsewhere](#files-and-settings). When the release has a new SOG_ER, update it as well: on a devbox,
  `.\xpp\install-SOG_ER.ps1 -Uninstall`, then install it [as the first time](#2-the-sog_er-model-in-each-environment);
  elsewhere, apply the new package.
- **Uninstall**: delete the tool's folder and `%APPDATA%\D365ERVersionManager`. For the model on a devbox:
  `.\xpp\install-SOG_ER.ps1 -Uninstall`, then `iisreset`.

### Build from the source

With the [.NET 10 SDK](https://dotnet.microsoft.com/download):

```powershell
git clone https://github.com/SogenOvitch/SOG_D365ERVersionManager.git
cd SOG_D365ERVersionManager
.\publish.ps1
```

This creates the tool in the `publish` folder. `-Zip` also writes the zip of a release in `artifacts`, and `-Package`, on a
devbox, the packages of SOG_ER. If PowerShell refuses to run the script, start it with
`powershell -ExecutionPolicy Bypass -File .\publish.ps1`.

## Using the tool

### Add a client and its environments

1. **Add client**, and give it a name. The rest can stay empty.
2. **Add environment**, a name, and its **Address**: paste any page of the environment, only the host is kept.
3. Tick **Production** if it is one: nothing is imported there unless you also tick **Allow imports into this production
   environment**.
4. **Detect** reads the directory of the client from the environment's sign-in page. A devbox needs it: it also finds the
   *Token resource*, which stays empty for an environment in the cloud.

### Sign in

**Connect** signs in and shows who you are in D365 and what you may do. The sign-in is Microsoft's: the account window of
Windows, or a page in your browser. The tool never sees the password, and the next starts do not ask again.

**No application has to be registered** in the client's directory: the tool signs in with an application of Microsoft
(PowerShell's), or on a devbox with the devbox's own. A client can block that. Then an administrator there registers an
application, and its id goes in **Application ID**:

- *Mobile and desktop applications*, with the redirect URIs `http://localhost` (browser) and
  `ms-appx-web://microsoft.aad.brokerplugin/<application ID>` (Windows);
- *Allow public client flows* turned on;
- the delegated permissions `Ax.FullAccess`, `CustomService.FullAccess` and `Odata.FullAccess` of *Dynamics ERP*.

### List the configurations

**Sync** lists the configurations and versions of the environment. The list stays on disk: sync again to refresh it.

- Select a configuration to see its versions. A tick on the configuration ticks its latest completed or shared version; a
  tick in the grid picks one version. Drafts cannot be ticked: D365 does not export them.
- **Search** looks into names, kinds, vendors and descriptions. **Filter** hides the rest of the tree.
- **Add filter** limits what the next Sync asks for. A version has to meet every filter.

| Field | Examples |
|---|---|
| Name, Description, Vendor, version description, Modified by | `SEPA*`, `*mapping*`, `!Test*`, `A..F`, `One,Two` |
| Status | `Completed,Shared`, `!Draft` |
| Version number (the internal one) | `12`, `>12`, `10..20`, `1,5,9` |
| Version date, modified date (UTC) | `2026-01-31`, `2026-01-01..2026-01-31`, `2026-01-31T08:00:00..` |

### Download, analyze, compare

- **Download** saves the ticked versions as XML. **Open folder** shows them. The *XML* column says *Outdated* when the
  version changed in D365 since.
- **Analyze** opens the ticked versions, at most one model, one mapping and one format.
- **Compare** takes two versions: both ticked here, or one here and one in another environment.

Analyze and Compare download what is missing first.

### Import

1. In the **source** environments, tick the versions to move.
2. Select the **target** environment, page **Import**, and choose **Check**. Nothing is imported yet.
3. Read the list:

| State | Meaning |
|---|---|
| Ready | Can be imported. *Details* says when the import **deletes a draft**, and whose it is |
| Already there | The environment has this very version: it is skipped |
| Blocked | D365 would refuse it. *Details* says why: usually a parent to import too |

4. **Import** asks for a confirmation, then imports one version after the other. When D365 refuses one, those that need it are
   skipped and the rest goes on. When the environment stops answering, nothing more is sent.

> [!WARNING]
> D365 keeps one draft per configuration. Importing a version **deletes the draft of that configuration** in the target
> environment, without a question of its own. The check and the confirmation name each one: complete it first if it matters.

An import cannot be undone from the tool: delete the version in D365. **Open log** shows what the tool imported there, and when.

## Files and settings

Everything is in `%APPDATA%\D365ERVersionManager`:

| File | Content |
|---|---|
| `clients.json` | The clients, environments and filters. No password, no token |
| `signins.cache` | The sign-ins, encrypted for your Windows user |
| `environments\<host>\versions.json` | The last list of the environment |
| `environments\<host>\xml\` | The versions downloaded |
| `environments\<host>\imports.log` | What was imported there |
| `settings.json` | The window |

The environment variable `D365ERVERSIONMANAGER_DATA` names another folder.

## How it works

SOG_ER is a JSON custom service, at `/api/services/SOG_ERServices/SOG_ERConfigurationService/`, with `getInfo`, `getVersions`,
`exportVersion` and `importVersion`. It runs as the signed-in user, under the security of D365, and leaves the work to the
standard ER classes: a file downloaded here is the one D365 exports.

The checks before an import are those of D365: a version number is never replaced, the version a configuration is based on has
to be there exactly, and its prerequisites at least in the version asked for. They are in the
[D365KnowledgeBase.ERCore](https://www.nuget.org/packages/D365KnowledgeBase.ERCore) package, for other tools to use. What it knows
about signing in to an environment is in [D365KnowledgeBase.SignIn](https://www.nuget.org/packages/D365KnowledgeBase.SignIn).

```
src\D365ERVersionManager         The window (WPF, .NET 10)
src\D365ERVersionManager.Core    Clients, sign-in, service, view models
tests\                           xUnit: dotnet test
tests\two-devboxes.md            Trying it between two devboxes: a checklist
xpp\SOG_ER                       The X++ model
xpp\SOG_ERTests                  Its tests, for a devbox
```

## Limitations

- Tried from end to end between two one-box development environments. Environments in the cloud use the same service and Microsoft's
  documented sign-in, but have not been tried yet: start with a sandbox.
- The check does not look at the prerequisites on D365 itself (application version, KB articles). D365 does, and refuses.
- Versions are not completed, shared or deleted from here: do it in D365.

## Troubleshooting

| Message | What to do |
|---|---|
| *The environment has no SOG_ER service* | Install the [model](#2-the-sog_er-model-in-each-environment). On a devbox, run `iisreset` after it |
| *The environment refused the sign-in* | The account is not a user of that D365, or is disabled |
| *... has no right to call SOG_ER there* | Give the user the [role](#2-the-sog_er-model-in-each-environment) |
| *This application is not allowed to call this environment* | On a devbox, use **Detect**. Elsewhere, see [Sign in](#sign-in) |
| *A Conditional Access policy of the directory refuses this sign-in* | Use an application registered by the client, see [Sign in](#sign-in) |
| *Unknown*, after an import | The environment did not answer, and may have gone on: wait a little, then **Check** again |

## License

[MIT](LICENSE). The components it ships have their own licences, in the `licenses` folder of the release.
