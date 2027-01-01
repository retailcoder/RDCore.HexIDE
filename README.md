# RDCore.HexIDE
<sup>_Ce document est disponible en [français](./README.fr.md)_</sup>

![VIVAT CUCUMIS](./assets/vivat-cucumis-stonecore.png)
<h6 align='center'>V I V A T ❤️ C U C U M I S ™</h6>
<p align='center'><small><a href='https://rubberduckvba.ca'>rubberduckvba.ca</a></small></p>
<hr/>

## Overview

This repository holds **RDCore for HexIDE**, the add-in that brings the [RDCore](https://github.com/rubberduck-vba/RDCore) platform into the [HexIDE](https://github.com/hexide-io/HexIDE) IDE:

- **RDCore.HexIDE**: the add-in. It registers RDCore's language server with HexIDE while an RDCore project (`.rdproj`) is open, opens `.rdproj` projects, offers RDCore's debugger to F5, and runs three client-side commands of RDCore's code actions and code lenses: a Rename action starts HexIDE's rename, a lens with one location opens its document at that location, and a references lens shows the references it counts in Find References. **Add-Ins → RDCore → Port to RDForms** ports the UserForm whose code is in front, once you agree; HexIDE then reloads the modules the port changed, which closes their code windows and loses their breakpoints and bookmarks. It needs an RDCore recent enough to keep all of the form's data and to give its event procedures the names RDForms calls, and says which one when yours is older. The server serves the modules of RD-VBA and VB6 projects (`.bas`, `.cls`, `.frm`, `.doccls`, `.rdform`, `.ctl`, `.pag` and `.dob`) and VBScript scripts (`.vbs`). HexIDE also gives the VB6 ones to its own VB6 language server, and takes RDCore's answer where it takes one server's. The add-in talks to the platform through the [RDCore.SDK.Protocols](https://www.nuget.org/packages/RDCore.SDK.Protocols) package, the platform's protocol, over HexIDE's own language-server connection.
- **RDCore.PlatformInstaller**: gets the RDCore platform onto the machine. With your consent it downloads the platform from RDCore's GitHub releases, checks it and deploys it. The add-in doesn't look for a newer release while it can use the one installed. It has no dependency on HexIDE.

**Add-Ins → RDCore → RDForms Designer** shows an RDForms form as RDForms draws it: the one whose code is in front, or one you pick from the open projects. Nothing of your project runs. Click a control, or pick it from the list above the properties, to see its properties by category or from A to Z, and its events. An event that has a procedure is in bold; **…**, a double-click or **Enter** goes to the procedure, and writes it first when there is none. The designer needs RDCore 0.8.0 or later. In its window, you can also:

- drag a control from the toolbox onto the form, or click it there and draw it on the form;
- move and resize controls with the mouse, on a grid of 8 pixels (**Snap to grid** turns it off, **Show grid** hides its dots, and **Alt** ignores it during a drag), or with the arrow keys: **Shift** resizes, and **Ctrl** goes by one pixel;
- select several controls with **Ctrl** or **Shift** and a click, or by dragging around them;
- change properties and delete controls. A color is picked from the square before it, typed, or chosen in the list of system colors, which typing filters;
- change the items of a ComboBox or a ListBox: **…** beside **Items** opens a table with a row for each item. **Enter** goes to the next item. Lines pasted in **Text** make one item each; pasted in another column, they fill it downwards;
- change **Anchor**, with an RDCore that gives the designer its sides: a button for each side of the container, and the control holds on to the sides that are turned on. With several controls that hold on to different sides, turning one on makes it the only side of all of them;
- give **Picture** or **Icon** a file, with an RDCore that takes a picture by its path: **…** asks for it, or you type its path from the project's folder, such as `assets/logo.png`. A file from outside the project is copied into its `assets` folder, and one that is in the project stays where it is. **✕** removes the picture, and so does **Delete** on either button. With RDCore 0.8.0 or later, a picture file that changed on disk is drawn as it is now when you come back to the designer;
- drag the borders of the toolbox and of the properties, or move them with the arrow keys. A narrow toolbox shows its icons only.

Each change is saved to the form's `.xaml` file at once. The window has its own **Undo** and **Redo** buttons (Ctrl+Z and Ctrl+Y on the form), which start over when something else changes the file. HexIDE opens the window at the side: drag it among the code windows for more room.

**Add-Ins → RDCore → New Form...** makes an empty RDForms form in the folder of the module in front, or else in the project's folder, under the name it proposes or one you type, and opens it in the designer. It is also a HexIDE command, and a button in the designer. It can be chosen while an RDCore project is open. If RDCore's language server hasn't started yet, the command opens one of the project's modules, which starts it. **Undo** in the designer deletes the two new files, as long as nothing else has changed them.

**Add-Ins → RDCore → Test Explorer** lists the unit tests of the open RDCore workspace, runs all of them, the ones that failed or the ones you pick, and goes to the line where a test failed. A result turns grey once the code has changed since its run. A run needs every file saved, and names those that aren't. The Test Explorer needs RDCore's unit testing extension, which you build from source: see [RDCore.UnitTesting](https://github.com/rubberduck-vba/RDCore.UnitTesting).

The platform itself, the RD-VBA runtime included, lives in the [RDCore](https://github.com/rubberduck-vba/RDCore) repository and runs as separate processes.

[![Build and Test](https://github.com/rubberduck-vba/RDCore.HexIDE/actions/workflows/build.yml/badge.svg)](https://github.com/rubberduck-vba/RDCore.HexIDE/actions/workflows/build.yml)
[![Coverage](https://img.shields.io/endpoint?url=https://raw.githubusercontent.com/rubberduck-vba/RDCore.HexIDE/badges/coverage.json)](https://github.com/rubberduck-vba/RDCore.HexIDE/actions/workflows/build.yml)

## Installation

The add-in is published as **alpha** [prereleases](https://github.com/rubberduck-vba/RDCore.HexIDE/releases), for evaluation. It runs on [HexIDE](https://github.com/hexide-io/HexIDE/releases) 0.12.0 or later, which trusts the root key the add-in is signed under. It works with RDCore 0.8.0 or a later 0.8 release, and offers to download one.

Download `rdcore-hexide-win-x64.zip` and its `.sha256` file into an empty folder, as every release uses the same file names. Check the zip against the `.sha256` file, and extract it into the `addins` folder beside HexIDE's executable: the archive's top folder is the package, and its name has the version. The add-in then finds or installs the RDCore platform, as described below.

### How the add-in finds RDCore

When an RDCore project opens, or a run starts, the add-in looks for RDCore's platform in this order:

1. The `platformRoot` setting, when it is set: an RDCore you chose, or a development build (see [Development settings](#development-settings)).
2. The platform in use in RDCore's folder of your local application data (`%LOCALAPPDATA%\RDCore\Platform` on Windows), which the add-in's installer and RDCore's `rdc install` share, when the add-in can use it.
3. An `rdc` on your PATH outside that folder, as an unpacked release archive leaves one. The add-in asks whether to use it, to install RDCore instead, or to locate another one.
4. Otherwise, the newest release that works with the add-in, downloaded from RDCore's GitHub releases once you agree, or an RDCore you locate instead. The add-in offers to locate one only with a question about a release or a found `rdc`: when there is neither, because no release works for your machine or the releases can't be reached, set `platformRoot` to use an RDCore you have.

An RDCore found on your PATH, or one you locate, is used only when it was built for your machine, with an RDCore.SDK.Protocols compatible with the add-in's, as the `protocols` of its `release.json` says: the same major and minor versions before 1.0, and the same major version from 1.0. An RDCore you chose is checked again at each start: when it no longer suits the add-in, the add-in says so and looks for another.

An installed RDCore must have been built with a compatible RDCore.SDK.Protocols too. When it wasn't, and no compatible version is installed beside it, the add-in says which version is installed and which RDCore.SDK.Protocols it needs, then goes on to steps 3 and 4. It doesn't remove the RDCore you have. If you answer **Not now**, or if no release can be downloaded, the project opens without RDCore's language server. After **Not now**, opening another project doesn't ask again until HexIDE restarts, but starting a run or porting a form does.

The add-in installs RDCore in the folder of step 2, and puts its `rdc` command on your PATH. It does not update an RDCore you chose: using one saves its folder as your `platformRoot` setting. Nothing is installed without your consent, nor while the add-in uses an RDCore already on the machine.

### What the package declares

The package's signed manifest names what the add-in does through HexIDE:

| Declaration | Why the add-in needs it |
|---|---|
| `languageServer.contribute` | It gives HexIDE RDCore's language server, which receives the source code of the modules and scripts it serves. |
| `project.read` | It opens `.rdproj` projects and lists their files, and it is told which projects are open, so that the language server and a run start in the right folder. |
| `program.run` | It offers RDCore's debugger to F5. When you start a run, or run tests in the Test Explorer, RDCore runs your project's code on your computer. |
| `project.write` | The **RDForms Designer** saves your changes to the form's `.xaml` file, and copies into the project a picture you choose from elsewhere. **New Form** creates a form's two files, which the designer's **Undo** deletes. The designer can also add an event procedure to the form's code. **Port to RDForms** changes your project's files once you agree: it replaces the UserForm's files, and changes the project file and the code of other modules that use the form. |
| `ui.contribute` | It adds **Port to RDForms**, **New Form**, the **RDForms Designer** and the **Test Explorer** to **Add-Ins → RDCore**, and the windows of the designer and the Test Explorer. |

HexIDE has no declaration for two things the add-in does outside it: it downloads the RDCore platform once you agree, and it puts the `rdc` command on your PATH.

### The publisher's signature

The published add-in is signed with RDCore's publisher key. HexIDE shows the fingerprint of the key that signed an add-in on the **Publisher** row of its add-in trust view (**Tools → Options → Add-Ins**). The fingerprint of RDCore's publisher key is, for every release after 0.4.0-alpha:

```
57CA 7DD2 BBD8 0B15 8BCD 1393 B904 4828 48E2 4163 DDCD 0408 1666 5864 A44D F928
```

Releases up to 0.4.0-alpha were signed with an earlier key, whose fingerprint is:

```
85B8 053E D1A2 E466 F45A 7B03 B69E 13CA 4B98 46A2 9F55 A373 73D7 810B DC4F DFED
```

A package with any other fingerprint was not signed by RDCore: do not install it.

Each release's package is signed by the repository's release workflow (`.github/workflows/release.yml`) when the release is tagged: nobody packs or signs a release by hand, and the publisher key is in neither the repository nor the package.

Either way of releasing works. Push the `v*` tag, and the workflow attaches the package to a draft release it creates, which a maintainer then publishes. Or create the release with its notes on the **Releases** page and publish it, which makes the tag, and the workflow attaches the package to that release, leaving its title and notes as they are.

## Building from source

From the repository root, with the .NET 11 SDK and PowerShell 7:

```
pwsh tools/Get-Dependencies.ps1
dotnet build RDCore.HexIDE.slnx
dotnet test RDCore.HexIDE.slnx
```

`Get-Dependencies.ps1` fetches the sources the add-in builds against, at the versions `tools/dependencies.json` pins, into `deps/`: HexIDE's add-in contract (`HexIDE.Core`). The RDCore.SDK.Protocols package comes from nuget.org.

`pwsh tools/Pack-Addin.ps1` lays the add-in out as a HexIDE add-in package in `artifacts/addins/rdcore/`: copy that folder into the `addins` folder beside HexIDE's executable. The package carries every assembly the add-in runs with, except the ones HexIDE shares with its add-ins (HexIDE.Core, Avalonia, StreamJsonRpc and what they depend on). Packing fails when an assembly the add-in needs is not in the package, among HexIDE's or in .NET, or is older than the version the add-in was built against. A package you pack yourself is unsigned, so HexIDE loads it only in developer mode with unsigned add-ins allowed. The package's logo is the duck, `assets/ducky.png`: HexIDE shows it on the add-in's options page once the package is signed, and its own placeholder for an unsigned package.

### Development settings

Two settings are for working on RDCore and on the add-in. The add-in reads them from `%LOCALAPPDATA%\RDCore\HexIDE\settings.json`, in every build, Release included: the file is in the user's own profile, and a user who never writes it is unaffected.

```json
{
  "platformRoot": "C:\\Dev\\RDCore\\artifacts\\rdcore-dev",
  "developmentFeed": "C:\\Dev\\RDCore.HexIDE\\artifacts\\feed"
}
```

- `platformRoot` runs the platform at that folder, such as a build's `artifacts/rdcore-dev`, instead of an installed one. Nothing is downloaded while it is set, and it wins over `developmentFeed`. A development build has no `release.json` and runs as it is; a folder with one, as a release's platform has, runs while it suits the add-in.
- `developmentFeed` downloads releases from a folder instead of GitHub, to try the question, the download and the installation before a release is published. `pwsh tools/New-DevelopmentFeed.ps1 -Platform <a built platform> -Version 0.1.0-dev.1 -Destination <folder> -ProtocolsVersion 0.8.0-alpha` writes one: `-ProtocolsVersion` names the RDCore.SDK.Protocols version a development build was built with, where a platform with a `release.json` names its own. The download is checked as a published release's is: the hosts, https, and its checksum. The add-in offers a release of the feed only when its platform was built with an RDCore.SDK.Protocols compatible with the add-in's, as it does for a published release.

## See also

- [RDCore in HexIDE](https://rubberduck-vba.github.io/RDCore/hexide.html): the add-in, in the RDCore documentation
- [RDCore](https://github.com/rubberduck-vba/RDCore): the platform, its runtime and its language server
- [RDCore.SDK.Protocols](https://github.com/rubberduck-vba/RDCore.SDK.Protocols): the platform's protocol, which the add-in talks to the platform through
- [HexIDE](https://github.com/hexide-io/HexIDE): the IDE for VB developers that this add-in extends
- [Code of Conduct](CODE_OF_CONDUCT.md)
- [Contributing](CONTRIBUTING.md): open to individuals under the [CLA](CLA.md); corporate contributions are planned

> [!IMPORTANT]
> **License:** RDCore.HexIDE is licensed under the GNU General Public License, version 3 or any later version ([LICENSE-GPLv3.md](LICENSE-GPLv3.md)). The license file reproduces the official text, in English. A French version of the license is available on request. What you build with RDCore is yours (see [RDCore's NOTICE](https://github.com/rubberduck-vba/RDCore/blob/main/NOTICE.md)).

<hr/>
<p align='center'><img alt='Logo™ 9562-7303 Québec inc.' src='./assets/vector-ducky.svg' style='width:200px; align:center;' /></p>
<h6 align='center'>V I V A T ❤️ C U C U M I S ™</h6>
<p align='center' style='font-size:8pt;'>
<small>© Copyright <strong>9562-7303 Québec inc.</strong> (2026)<br/><em>Seul, &quot;Rubberduck&quot; est utilisé pour fins de référence au projet open-source legacy <strong>utilisé publiquement ainsi depuis 2015</strong> et sans lien ni affiliation avec tout tiers détenteur d'une marque semblable dans quelque juridiction que ce soit.<br/>&quot;Rubberduck VBA&quot;, &quot;RDCore&quot; et &quot;VIVAT CUCUMIS&quot; sont des marques de commerce revendiquées par 9562-7303 Québec inc. (en attente); Toutes les marques appartiennent à leur détenteur respectif.<br/>RDCore.HexIDE n'est pas un produit de Microsoft et n'est pas affilié à Microsoft, ni directement, ni indirectement.</em><br/><br/><em>If used alone, &quot;Rubberduck&quot; is used as a reference to the legacy open-source project <strong>the same way it has been used publicly since 2015</strong> and without any links or affiliation with any third-party trademark holders of a similar trademark in any jurisdiction.<br/>&quot;Rubberduck VBA&quot;, &quot;RDCore&quot; and &quot;VIVAT CUCUMIS&quot; are trademarks claimed by 9562-7303 Québec inc. (pending). All trademarks belong to their respective owners.<br/>RDCore.HexIDE is not a Microsoft product and is not affiliated with Microsoft, directly or indirectly.</em></small>
</p>
