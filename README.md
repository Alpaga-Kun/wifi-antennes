<p align="center">
  <img src="assets/icon.png" width="96" alt="Icône Wi-Fi Antennes">
</p>

<h1 align="center">Wi-Fi Antennes</h1>

<p align="center">
  📶 Mesure, place et optimise la réception Wi-Fi de ton PC — même connecté à un autre réseau.
</p>

---

Tu as une carte Wi-Fi avec des antennes à l'arrière de ta tour et une connexion qui décroche ?
**Wi-Fi Antennes** mesure en direct le signal d'un réseau **que tu choisis** (même si tu es connecté à un
autre), t'aide à **orienter les antennes** et **corrige automatiquement** les réglages Windows et de la carte
qui font perdre du signal — le tout **sans jamais se connecter au réseau que tu analyses**, par simple écoute
des bornes.

> 🔒 L'application lit seulement ce que les bornes diffusent en clair dans l'air (canal, norme, charge). Elle
> ne se connecte pas aux réseaux des autres, n'intercepte aucun trafic et ne contient aucun outil d'intrusion.

## 🧭 Six pages

| | |
|---|---|
| 🏠 **Tableau de bord** | Jauge en direct, historique, bornes captées, positions notées et le conseil le plus utile du moment. Choisis en haut le **réseau à optimiser** ; clique une borne pour **suivre précisément celle-ci**. |
| 📡 **Orientation en direct** | Grand affichage + **bip dont la hauteur suit le signal** (aigu = mieux) pour régler sans regarder l'écran, et un **assistant antenne par antenne** qui te dit quel sens essayer (« antenne 1, un cran vers la droite → »), mesure le gain et te fait converger vers le meilleur réglage. |
| 🎯 **Test guidé** | Fait passer les antennes par 5 orientations types (+ tes positions perso), mesure chacune sur plusieurs scans, classe les résultats et dit si l'écart est **réel ou juste du bruit**. |
| 📊 **Tests pro** | Cinq tests chiffrés avec verdict : **stabilité** (médiane, pire 10 %, variations), **canaux & brouillage**, **bornes du réseau** (norme, largeur, charge), **qualité de liaison** (latence, gigue, pertes) et **historique des coupures** sur 7 jours. Rapport exportable pour un ticket d'assistance. |
| ⚡ **Optimiser** | Détecte et **corrige automatiquement** les réglages qui dégradent le Wi-Fi (mode d'alimentation, veille PCIe, économie d'énergie de la carte, itinérance, bande privilégiée, largeur de canal), peut **basculer sur la meilleure borne**, et **remet tout à l'état initial** en un clic (chaque valeur modifiée est sauvegardée avant). |
| 💡 **Conseils** | Diagnostic en direct + ce qui améliore vraiment la réception (hauteur, antenne déportée, adaptateur USB, câble). |

## ✨ En plus

- **Réseau cible indépendant de la connexion** : optimise « WiFi ECLA » tout en restant connecté à un partage de connexion.
- **Mesures fraîches** : les valeurs périmées des bornes sont écartées, pour ne pas lire un vieux signal.
- **Suivi d'une borne précise**, export CSV, mémoire du dernier réseau, fenêtre toujours visible, son activable.

## ⬇️ Installation

### Option 1 : télécharger l'exe

1. Va dans [**Releases**](../../releases/latest) et télécharge `WifiAntennes.exe`.
2. Lance-le. Aucune installation, aucune dépendance (utilise .NET Framework 4.x, inclus dans Windows 10/11).

> ⚠️ L'exe n'est pas signé : Windows SmartScreen peut afficher un avertissement.
> Clique sur **Informations complémentaires → Exécuter quand même**, ou compile-le toi-même (option 2).

### Option 2 : compiler depuis les sources

Aucun outil à installer : le script utilise le compilateur C# fourni avec Windows.

```powershell
git clone https://github.com/Alpaga-Kun/wifi-antennes.git
cd wifi-antennes
powershell -ExecutionPolicy Bypass -File .\build.ps1            # -> dist\WifiAntennes.exe
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Install   # + installe et crée les raccourcis Bureau / menu Démarrer
```

## 🧭 Utilisation

1. Choisis ton réseau en haut à droite (par défaut : le dernier choisi, sinon celui auquel tu es connecté).
2. Attends 2-3 mesures : la première valeur devient la **référence** 📍.
3. Bouge les antennes **doucement**, attends **~5 s par position** (les valeurs sont moyennées sur 2 scans).
4. Quand une position est bonne, clique sur **Noter la position**.
5. Garde la meilleure ⭐.

**Astuces**
- Des écarts de 1-2 dB sont du bruit ; à partir de **+5 dB**, c'est un vrai gain.
- Antennes **verticales**, le plus **haut** possible, sans métal (boîtier, bureau) devant.
- Coupe le partage de connexion de ton téléphone pendant les tests : il peut émettre sur le même canal et fausser les mesures.

## 🧪 Test d'orientation guidé

Bouton **Test d'orientation** en haut à droite :

1. Le dessin montre comment placer les antennes (vu de derrière le PC) : deux verticales, une verticale + une horizontale, en V, parallèles à 45°, deux horizontales.
2. Place-les, lâche-les, clique sur **Mesurer cette position** : 6 scans (~15 s), le premier est ignoré le temps que tout se stabilise. Un son indique la fin.
3. Le test passe tout seul à la position suivante. **Ajouter une position** permet de tester autre chose (tour tournée, PC déplacé…).
4. Le **classement** et le **verdict** indiquent si le gagnant l'est vraiment (écart ≥ 3 dB et supérieur au bruit de mesure), et **Revérifier le gagnant** contrôle que le signal n'a pas simplement varié entre-temps.

## 💡 Conseils & diagnostic en direct

Bouton **Conseils** en haut : à gauche, un diagnostic recalculé à chaque scan (✅ OK, ℹ️ info, ⚠️ à corriger) ; à droite, les solutions qui marchent le mieux (antennes en hauteur, antenne déportée sur câble, adaptateur USB + rallonge, réglages avancés de la carte, économie d'énergie, pilote, Ethernet), avec des raccourcis vers les réglages Wi-Fi de Windows et les propriétés de la carte.

## 📊 Niveaux de signal

| Signal | Niveau | En pratique |
|---|---|---|
| ≥ -60 dBm | 🟢 Excellent | Tout passe |
| -67 à -60 | 🟢 Bon | Visio, streaming OK |
| -72 à -67 | 🟡 Moyen | Utilisable, quelques ralentissements |
| -78 à -72 | 🟠 Faible | Coupures probables |
| < -78 | 🔴 Très faible | Connexion instable |

## ⚙️ Fonctionnement

- Lecture des bornes via l'**API Wi-Fi native de Windows** (`wlanapi.dll` : `WlanScan`, `WlanGetNetworkBssList`).
- Interface **WinForms** dessinée sur mesure (thème sombre, icônes Segoe Fluent), compatible écrans haute résolution.
- Sources en C# dans [`src/`](src) : moteur de mesure, tableau de bord, orientation en direct, tests pro, optimisation.

> 🔒 Sur Windows 11, l'accès à la liste des bornes Wi-Fi nécessite que la **localisation** soit autorisée pour les applications de bureau
> (*Paramètres → Confidentialité et sécurité → Localisation*). L'application ne lit ni n'envoie ta position : tout reste en local.

## 🔒 Sécurité & confidentialité

| | |
|---|---|
| 🌐 **Aucune connexion réseau** | L'application ne contacte aucun serveur : pas de télémétrie, pas de mise à jour automatique, pas de publicité. |
| 👤 **Aucune donnée personnelle collectée** | Seul le nom du dernier réseau choisi est enregistré localement (`%APPDATA%\WifiAntennes\reseau.txt`). Les positions notées restent en mémoire, sauf si tu les exportes toi-même en CSV. |
| 🛡️ **Droits standard** | Pas de droits administrateur demandés, aucune modification de la configuration Wi-Fi ou du système : lecture seule. |
| 📦 **Zéro dépendance** | Quelques fichiers source, compilables avec le compilateur intégré à Windows : rien à télécharger, rien à faire confiance en plus. |

**Vérifier l'exe téléchargé** : compare son empreinte avec celle indiquée dans la release :

```powershell
Get-FileHash .\WifiAntennes.exe -Algorithm SHA256
```

Pour une confiance totale, compile-le toi-même depuis les sources (`build.ps1`).

## 📄 Licence

[MIT](LICENSE)
