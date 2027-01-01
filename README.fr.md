# RDCore.HexIDE
<sup>_This document is available in [English](./README.md)_</sup>

![VIVAT CUCUMIS](./assets/vivat-cucumis-stonecore.png)
<h6 align='center'>V I V A T ❤️ C U C U M I S ™</h6>
<p align='center'><small><a href='https://rubberduckvba.ca'>rubberduckvba.ca</a></small></p>
<hr/>

## Aperçu

Ce dépôt contient **RDCore pour HexIDE**, l'add-in qui amène la plateforme [RDCore](https://github.com/rubberduck-vba/RDCore) dans l'IDE [HexIDE](https://github.com/hexide-io/HexIDE) :

- **RDCore.HexIDE** : l'add-in. Il inscrit le serveur de langage de RDCore auprès de HexIDE tant qu'un projet RDCore (`.rdproj`) est ouvert, ouvre les projets `.rdproj`, offre le débogueur de RDCore à F5, et exécute côté client trois commandes des actions de code et des lentilles de code de RDCore : une action Renommer lance le renommage de HexIDE, une lentille qui mène à un seul emplacement ouvre son document à cet emplacement, et une lentille de références montre dans Find References les références qu'elle compte. **Modules complémentaires → RDCore → Porter vers RDForms** porte le UserForm dont le code est au premier plan, une fois que vous l'acceptez; HexIDE recharge ensuite les modules que le portage a modifiés, ce qui ferme leurs fenêtres de code et fait perdre leurs points d'arrêt et leurs signets. La commande exige un RDCore assez récent pour garder toutes les données du formulaire et donner à ses procédures d'événement les noms qu'appelle RDForms, et indique lequel quand le vôtre est plus ancien. Le serveur dessert les modules des projets RD-VBA et VB6 (`.bas`, `.cls`, `.frm`, `.doccls`, `.rdform`, `.ctl`, `.pag` et `.dob`) et les scripts VBScript (`.vbs`). HexIDE donne aussi ceux de VB6 à son propre serveur de langage VB6, et retient la réponse de RDCore là où il n'en retient qu'une. L'add-in parle à la plateforme par le paquet [RDCore.SDK.Protocols](https://www.nuget.org/packages/RDCore.SDK.Protocols), le protocole de la plateforme, sur la connexion de serveur de langage de HexIDE elle-même.
- **RDCore.PlatformInstaller** : installe la plateforme RDCore sur le poste. Avec votre consentement, il télécharge la plateforme depuis les publications GitHub de RDCore, la vérifie et la déploie. L'add-in ne cherche pas de publication plus récente tant qu'il peut utiliser celle qui est installée. Il ne dépend aucunement de HexIDE.

**Modules complémentaires → RDCore → Concepteur RDForms** affiche un formulaire RDForms tel que RDForms le dessine : celui dont le code est au premier plan, ou un autre que vous choisissez parmi les projets ouverts. Rien de votre projet n'est exécuté. Cliquez sur un contrôle, ou choisissez-le dans la liste au-dessus des propriétés, pour voir ses propriétés par catégorie ou de A à Z, et ses événements. Un événement qui a une procédure est en gras; **…**, un double-clic ou **Entrée** mène à la procédure, et l'écrit d'abord s'il n'y en a pas. Le concepteur exige RDCore 0.8.0 ou une version ultérieure. Dans sa fenêtre, vous pouvez aussi :

- glisser un contrôle de la boîte à outils sur le formulaire, ou cliquer dessus puis le dessiner sur le formulaire;
- déplacer et redimensionner les contrôles à la souris, sur une grille de 8 pixels (**Aligner sur la grille** la désactive, **Afficher la grille** cache ses points, et **Alt** l'ignore pendant que vous glissez un contrôle), ou avec les touches fléchées : **Maj** redimensionne, et **Ctrl** avance d'un pixel;
- sélectionner plusieurs contrôles avec **Ctrl** ou **Maj** et un clic, ou en traçant un cadre autour d'eux;
- modifier les propriétés et supprimer des contrôles. Une couleur se choisit avec le carré qui la précède, se tape, ou se prend dans la liste des couleurs système, que la saisie filtre;
- modifier les éléments d'un ComboBox ou d'un ListBox : **…** à côté de **Items** ouvre un tableau avec une ligne par élément. **Entrée** passe à l'élément suivant. Les lignes collées dans **Text** créent chacune un élément; collées dans une autre colonne, elles la remplissent vers le bas;
- modifier **Anchor**, avec un RDCore qui donne ses côtés au concepteur : un bouton pour chaque côté du conteneur, et le contrôle est ancré aux côtés activés. Quand plusieurs contrôles sont ancrés à des côtés différents, en activer un en fait le seul côté de tous;
- donner un fichier à **Picture** ou à **Icon**, avec un RDCore qui prend une image par son chemin : **…** le demande, ou vous tapez son chemin à partir du dossier du projet, comme `assets/logo.png`. Un fichier hors du projet est copié dans son dossier `assets`, et un fichier du projet reste où il est. **✕** retire l'image, tout comme **Suppr** sur l'un des deux boutons. Avec RDCore 0.8.0 ou une version ultérieure, un fichier image modifié sur le disque est dessiné tel qu'il est maintenant quand vous revenez au concepteur;
- glisser les bordures de la boîte à outils et des propriétés, ou les déplacer avec les touches fléchées. Une boîte à outils étroite ne montre que ses icônes.

Chaque modification est enregistrée aussitôt dans le fichier `.xaml` du formulaire. La fenêtre a ses propres boutons Annuler et Rétablir (Ctrl+Z et Ctrl+Y sur le formulaire), qui repartent de zéro quand autre chose modifie le fichier. HexIDE ouvre la fenêtre sur le côté : glissez-la parmi les fenêtres de code pour avoir plus d'espace.

**Modules complémentaires → RDCore → Nouveau formulaire...** crée un formulaire RDForms vide dans le dossier du module au premier plan, sinon dans le dossier du projet, sous le nom proposé ou un nom que vous saisissez, et l'ouvre dans le concepteur. C'est aussi une commande de HexIDE et un bouton du concepteur. La commande peut être choisie tant qu'un projet RDCore est ouvert. Si le serveur de langage de RDCore n'est pas encore démarré, elle ouvre un module du projet, ce qui le démarre. **Annuler**, dans le concepteur, supprime les deux nouveaux fichiers, tant que rien d'autre ne les a modifiés.

**Modules complémentaires → RDCore → Explorateur de tests** liste les tests unitaires de l'espace de travail RDCore ouvert, les exécute tous, ou seulement les échecs ou ceux que vous choisissez, et va à la ligne où un test a échoué. Un résultat devient gris dès que le code a changé depuis son exécution. Une exécution exige que tous les fichiers soient enregistrés, et nomme ceux qui ne le sont pas. L'explorateur de tests exige l'extension de tests unitaires de RDCore, que vous compilez à partir des sources : voir [RDCore.UnitTesting](https://github.com/rubberduck-vba/RDCore.UnitTesting).

La plateforme elle-même, incluant le _runtime_ RD-VBA, se trouve dans le dépôt [RDCore](https://github.com/rubberduck-vba/RDCore) et s'exécute dans des processus distincts.

[![Build and Test](https://github.com/rubberduck-vba/RDCore.HexIDE/actions/workflows/build.yml/badge.svg)](https://github.com/rubberduck-vba/RDCore.HexIDE/actions/workflows/build.yml)
[![Coverage](https://img.shields.io/endpoint?url=https://raw.githubusercontent.com/rubberduck-vba/RDCore.HexIDE/badges/coverage.json)](https://github.com/rubberduck-vba/RDCore.HexIDE/actions/workflows/build.yml)

## Installation

L'add-in est publié en [préversions](https://github.com/rubberduck-vba/RDCore.HexIDE/releases) **alpha**, pour évaluation. Il fonctionne avec [HexIDE](https://github.com/hexide-io/HexIDE/releases) 0.12.0 ou une version ultérieure, qui fait confiance à la clé racine sous laquelle il est signé. Il fonctionne avec RDCore 0.8.0 ou une publication 0.8 plus récente, et offre d'en télécharger une.

Téléchargez `rdcore-hexide-win-x64.zip` et son fichier `.sha256` dans un dossier vide, car les noms de fichiers sont les mêmes à chaque version. Vérifiez le zip à l'aide du fichier `.sha256`, et extrayez-le dans le dossier `addins` à côté de l'exécutable de HexIDE : le dossier racine de l'archive est le paquet, et son nom contient la version. L'add-in trouve ou installe ensuite la plateforme RDCore, comme décrit ci-dessous.

### Comment l'add-in trouve RDCore

Quand un projet RDCore s'ouvre, ou qu'une exécution démarre, l'add-in cherche la plateforme de RDCore dans cet ordre :

1. Le réglage `platformRoot`, s'il est défini : un RDCore que vous avez choisi, ou un build de développement (voir [Réglages de développement](#réglages-de-développement)).
2. La plateforme en usage dans le dossier de RDCore de vos données d'application locales (`%LOCALAPPDATA%\RDCore\Platform` sous Windows), que partagent l'installateur de l'add-in et la commande `rdc install` de RDCore, quand l'add-in peut l'utiliser.
3. Une commande `rdc` dans votre PATH, hors de ce dossier, comme en laisse une archive de publication décompressée. L'add-in demande s'il faut l'utiliser, installer RDCore à la place, ou en localiser un autre.
4. Sinon, la publication la plus récente qui fonctionne avec l'add-in, téléchargée depuis les publications GitHub de RDCore une fois que vous l'acceptez, ou un RDCore que vous localisez à la place. L'add-in n'offre d'en localiser un qu'avec une question au sujet d'une publication ou d'un `rdc` trouvé : quand il n'y a ni l'un ni l'autre, parce qu'aucune publication ne convient à votre poste ou que les publications sont injoignables, réglez `platformRoot` pour utiliser un RDCore que vous avez.

Un RDCore trouvé dans votre PATH, ou que vous localisez, n'est utilisé que s'il a été bâti pour votre poste, avec un RDCore.SDK.Protocols compatible avec celui de l'add-in, comme le dit le `protocols` de son `release.json` : les mêmes versions majeure et mineure avant 1.0, et la même version majeure à partir de 1.0. Un RDCore que vous avez choisi est vérifié de nouveau à chaque démarrage : s'il ne convient plus à l'add-in, l'add-in le dit et en cherche un autre.

Un RDCore installé doit aussi avoir été bâti avec un RDCore.SDK.Protocols compatible. Sinon, et si aucune version compatible n'est installée à côté, l'add-in dit quelle version est installée et de quel RDCore.SDK.Protocols il a besoin, puis passe aux étapes 3 et 4. Il ne supprime pas le RDCore que vous avez. Si vous répondez **Pas maintenant**, ou si aucune publication ne peut être téléchargée, le projet s'ouvre sans le serveur de langage de RDCore. Après **Pas maintenant**, ouvrir un autre projet ne repose pas la question avant le redémarrage de HexIDE, mais démarrer une exécution ou porter un formulaire la repose.

L'add-in installe RDCore dans le dossier de l'étape 2, et ajoute sa commande `rdc` à votre PATH. Il ne met pas à jour un RDCore que vous avez choisi : l'utiliser enregistre son dossier comme votre réglage `platformRoot`. Rien n'est installé sans votre accord, ni tant que l'add-in utilise un RDCore déjà sur le poste.

### Ce que le paquet déclare

Le manifeste signé du paquet nomme ce que l'add-in fait par l'entremise de HexIDE :

| Déclaration | Pourquoi l'add-in en a besoin |
|---|---|
| `languageServer.contribute` | Il donne à HexIDE le serveur de langage de RDCore, qui reçoit le code source des modules et des scripts qu'il dessert. |
| `project.read` | Il ouvre les projets `.rdproj` et liste leurs fichiers, et il est informé des projets ouverts, pour que le serveur de langage et une exécution démarrent dans le bon dossier. |
| `program.run` | Il offre le débogueur de RDCore à F5. Quand vous démarrez une exécution, ou exécutez des tests dans l'explorateur de tests, RDCore exécute le code de votre projet sur votre ordinateur. |
| `project.write` | Le **Concepteur RDForms** enregistre vos modifications dans le fichier `.xaml` du formulaire, et copie dans le projet une image que vous choisissez hors de celui-ci. **Nouveau formulaire** crée les deux fichiers d'un formulaire, que la commande **Annuler** du concepteur supprime. Le concepteur peut aussi ajouter une procédure d'événement au code du formulaire. **Porter vers RDForms** modifie les fichiers de votre projet une fois que vous l'acceptez : la commande remplace les fichiers du UserForm, et modifie le fichier de projet et le code des autres modules qui utilisent le formulaire. |
| `ui.contribute` | Il ajoute **Porter vers RDForms**, **Nouveau formulaire**, le **Concepteur RDForms** et l'**Explorateur de tests** sous **Modules complémentaires → RDCore**, ainsi que les fenêtres du concepteur et de l'explorateur de tests. |

HexIDE n'a pas de déclaration pour deux choses que l'add-in fait en dehors de lui : il télécharge la plateforme RDCore une fois que vous l'acceptez, et il ajoute la commande `rdc` à votre PATH.

### La signature de l'éditeur

L'add-in publié est signé avec la clé d'éditeur de RDCore. HexIDE affiche l'empreinte de la clé qui a signé un add-in à la ligne **Éditeur** de sa vue de confiance des add-ins (**Outils → Options → Modules complémentaires**). L'empreinte de la clé d'éditeur de RDCore est, pour toute publication après 0.4.0-alpha :

```
57CA 7DD2 BBD8 0B15 8BCD 1393 B904 4828 48E2 4163 DDCD 0408 1666 5864 A44D F928
```

Les publications jusqu'à 0.4.0-alpha ont été signées avec une clé antérieure, dont l'empreinte est :

```
85B8 053E D1A2 E466 F45A 7B03 B69E 13CA 4B98 46A2 9F55 A373 73D7 810B DC4F DFED
```

Un paquet dont l'empreinte est autre n'a pas été signé par RDCore : ne l'installez pas.

Le paquet de chaque publication est signé par le workflow de publication du dépôt (`.github/workflows/release.yml`) au moment où la publication reçoit son étiquette : personne n'empaquette ni ne signe une publication à la main, et la clé d'éditeur ne se trouve ni dans le dépôt ni dans le paquet.

Les deux façons de publier fonctionnent. Poussez l'étiquette `v*`, et le workflow joint le paquet à une publication brouillon qu'il crée, qu'un mainteneur publie ensuite. Ou créez la publication avec ses notes dans la page **Releases** et publiez-la, ce qui crée l'étiquette, et le workflow joint le paquet à cette publication, sans toucher à son titre ni à ses notes.

## Compiler à partir des sources

À partir de la racine du dépôt, avec le SDK .NET 11 et PowerShell 7 :

```
pwsh tools/Get-Dependencies.ps1
dotnet build RDCore.HexIDE.slnx
dotnet test RDCore.HexIDE.slnx
```

`Get-Dependencies.ps1` récupère dans `deps/` les sources contre lesquelles l'add-in est bâti, aux versions que fixe `tools/dependencies.json` : le contrat d'add-in de HexIDE (`HexIDE.Core`). Le paquet RDCore.SDK.Protocols provient de nuget.org.

`pwsh tools/Pack-Addin.ps1` dispose l'add-in en paquet d'add-in HexIDE dans `artifacts/addins/rdcore/` : copiez ce dossier dans le dossier `addins` à côté de l'exécutable de HexIDE. Le paquet contient chaque assembly dont l'add-in a besoin pour s'exécuter, sauf celles que HexIDE partage avec ses add-ins (HexIDE.Core, Avalonia, StreamJsonRpc et ce dont elles dépendent). La mise en paquet échoue quand une assembly nécessaire à l'add-in ne se trouve ni dans le paquet, ni parmi celles de HexIDE, ni dans .NET, ou y est plus ancienne que la version contre laquelle l'add-in a été bâti. Un paquet que vous disposez vous-même n'est pas signé : HexIDE ne le charge donc qu'en mode développeur, avec les add-ins non signés permis. Le logo du paquet est le canard, `assets/ducky.png` : HexIDE l'affiche dans la page d'options de l'add-in une fois le paquet signé, et affiche sa propre image par défaut pour un paquet non signé.

### Réglages de développement

Deux réglages servent au travail sur RDCore et sur l'add-in. L'add-in les lit dans `%LOCALAPPDATA%\RDCore\HexIDE\settings.json`, dans toutes ses versions, Release comprise : le fichier est dans le profil de l'utilisateur, et qui ne l'écrit jamais n'est touché en rien.

```json
{
  "platformRoot": "C:\\Dev\\RDCore\\artifacts\\rdcore-dev",
  "developmentFeed": "C:\\Dev\\RDCore.HexIDE\\artifacts\\feed"
}
```

- `platformRoot` exécute la plateforme de ce dossier, comme le `artifacts/rdcore-dev` d'un build, au lieu d'une plateforme installée. Rien n'est téléchargé tant qu'il est réglé, et il l'emporte sur `developmentFeed`. Un build de développement n'a pas de `release.json` et s'exécute tel quel; un dossier qui en a un, comme la plateforme d'une publication, s'exécute tant qu'il convient à l'add-in.
- `developmentFeed` télécharge les publications d'un dossier plutôt que de GitHub, pour essayer la question, le téléchargement et l'installation avant qu'une publication n'existe. `pwsh tools/New-DevelopmentFeed.ps1 -Platform <une plateforme bâtie> -Version 0.1.0-dev.1 -Destination <dossier> -ProtocolsVersion 0.8.0-alpha` en écrit un : `-ProtocolsVersion` nomme la version de RDCore.SDK.Protocols avec laquelle un build de développement a été bâti, là où une plateforme munie d'un `release.json` nomme la sienne. Le téléchargement est vérifié comme celui d'une publication : les hôtes, https, et sa somme de contrôle. L'add-in n'offre une publication de ce dossier que si sa plateforme a été bâtie avec un RDCore.SDK.Protocols compatible avec celui de l'add-in, comme il le fait pour une publication sur GitHub.

## Voir aussi

- [RDCore dans HexIDE](https://rubberduck-vba.github.io/RDCore/hexide.fr.html) : l'add-in, dans la documentation de RDCore
- [RDCore](https://github.com/rubberduck-vba/RDCore) : la plateforme, son _runtime_ et son serveur de langage
- [RDCore.SDK.Protocols](https://github.com/rubberduck-vba/RDCore.SDK.Protocols) : le protocole de la plateforme, par lequel l'add-in lui parle
- [HexIDE](https://github.com/hexide-io/HexIDE) : l'environnement de développement pour les développeurs VB que cet add-in étend
- [Code de conduite](CODE_OF_CONDUCT.fr.md)
- [Contribuer](CONTRIBUTING.md) : ouvert aux individus selon le [CLA](CLA.fr.md); les contributions corporatives sont prévues

> [!IMPORTANT]
> **Licence :** RDCore.HexIDE est distribué sous la Licence publique générale GNU, version 3 ou toute version ultérieure ([LICENSE-GPLv3.md](LICENSE-GPLv3.md)). Le fichier de licence reproduit le texte officiel, en anglais. Une version française de la licence est disponible sur demande. Ce que vous construisez avec RDCore vous appartient (voir l'[AVIS de RDCore](https://github.com/rubberduck-vba/RDCore/blob/main/NOTICE.md)).

<hr/>
<p align='center'><img alt='Logo™ 9562-7303 Québec inc.' src='./assets/vector-ducky.svg' style='width:200px; align:center;' /></p>
<h6 align='center'>V I V A T ❤️ C U C U M I S ™</h6>
<p align='center' style='font-size:8pt;'>
<small>© Copyright <strong>9562-7303 Québec inc.</strong> (2026)<br/><em>Seul, &quot;Rubberduck&quot; est utilisé pour fins de référence au projet open-source legacy <strong>utilisé publiquement ainsi depuis 2015</strong> et sans lien ni affiliation avec tout tiers détenteur d'une marque semblable dans quelque juridiction que ce soit.<br/>&quot;Rubberduck VBA&quot;, &quot;RDCore&quot; et &quot;VIVAT CUCUMIS&quot; sont des marques de commerce revendiquées par 9562-7303 Québec inc. (en attente); Toutes les marques appartiennent à leur détenteur respectif.<br/>RDCore.HexIDE n'est pas un produit de Microsoft et n'est pas affilié à Microsoft, ni directement, ni indirectement.</em><br/><br/><em>If used alone, &quot;Rubberduck&quot; is used as a reference to the legacy open-source project <strong>the same way it has been used publicly since 2015</strong> and without any links or affiliation with any third-party trademark holders of a similar trademark in any jurisdiction.<br/>&quot;Rubberduck VBA&quot;, &quot;RDCore&quot; and &quot;VIVAT CUCUMIS&quot; are trademarks claimed by 9562-7303 Québec inc. (pending). All trademarks belong to their respective owners.<br/>RDCore.HexIDE is not a Microsoft product and is not affiliated with Microsoft, directly or indirectly.</em></small>
</p>
