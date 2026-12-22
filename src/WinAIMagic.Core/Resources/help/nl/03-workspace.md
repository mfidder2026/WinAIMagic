---
title: Werken in een map
icon: Folder
keywords: werkmap bestanden paneel voorbeeld afbeelding broncode ontwikkelaar map bestanden schrijven lezen uitvoeren commando rechten LSU toestaan vragen weigeren WINAIMAGIC.md geleerd PowerShell sandbox afscherming sleutels wachtwoorden internet terugzetten ongedaan momentopname git server draaien
---
Geef het model een map, en het kan daar echt werken: bestanden lezen en schrijven, scripts uitvoeren, logbestanden lezen en net zo lang verbeteren tot het werkt. Commando's draaien in PowerShell.

## Een werkmap kiezen
Klik in de chat op **Werkmap** en kies een map. De map geldt voor dat gesprek.

## De bestanden ernaast
De knop **</>** naast de werkmap zet rechts van de chat een paneel aan met de bestanden van de werkmap. Klik een map open, of klik een bestand om het onder de lijst te zien: tekst en code met kleuren, of een afbeelding. Een kleine afbeelding, zoals een sprite, wordt scherp vergroot. Wat het model schrijft, zie je binnen een seconde, ook in het bestand dat open staat; een stip staat bij wat net gewijzigd is.
- Het paneel leest alleen. Met een rechtermuisklik open je een bestand in zijn eigen programma, toon je het in Verkenner of kopieer je het pad. Een programma of script start je vanuit het paneel niet.
- Bovenin het paneel: alles inklappen, vernieuwen, de map in Verkenner en in Terminal openen.
- Van een binair bestand (zoals een .prg) is er niets te tonen; van een bestand groter dan 1 MB zie je het begin. Verborgen bestanden en .git staan er niet in.
- Sleep de linkerrand om het paneel breder te maken, en de streep onder de lijst om het voorbeeld hoger te maken.

## Rechten: L S U
Naast de werkmapknop staan drie letters. Per soort actie kies je **Toestaan**, **Eerst vragen** of **Weigeren**:
- **L – Lezen**: mappen bekijken en bestanden lezen (standaard: toestaan)
- **S – Schrijven**: bestanden maken en aanpassen (standaard: eerst vragen)
- **U – Uitvoeren**: commando's, scripts en apps starten (standaard: eerst vragen)

Bij "eerst vragen" verschijnt een kaart met precies wat het model wil doen. Kies **Toestaan**, **Weigeren** of **Altijd in dit gesprek**. Enter is Toestaan, Esc is Weigeren.

> Het model kan alleen binnen de werkmap schrijven. Een koppeling naar buiten de map werkt niet.

## Commando's zijn afgeschermd
Wat het model met **Uitvoeren** start, draait een trede lager dan je eigen programma's, ook in de Studio. Windows bewaakt dat, ook voor de scripts en programma's die het commando start:
- **Schrijven** kan alleen in de werkmap en in tijdelijke mappen en buildcaches van WinAIMagic. Je andere bestanden en je Windows-instellingen kan een commando niet wijzigen. Niet beschermd zijn een stick of schijf met FAT32 of exFAT (die kent geen rechten per bestand) en de map `AppData\LocalLow`, die Windows zelf openzet.
- **Git** werkt gewoon (add, commit, branch, merge), maar het model kan `.git/config` en `.git/hooks` niet wijzigen: git start wat daarin staat buiten de afscherming. Een nieuwe `git init` of `git clone` mag wel; daarna zet de app hooks en instellingen die een programma starten uit. Ze blijven staan met `.winaimagic-off` achter hun naam.
- **Openen** met `start` werkt voor documenten, mappen en webadressen. Een script of een net gebouwd programma start binnen de afscherming.
- **Een merkje op je bestanden**: Windows moet weten waar een commando wel mag schrijven. Daarom zet de app een merkje op de bestanden in de werkmap. Je eigen programma's merken daar niets van. Het gaat weg als je de afscherming uitzet, of als je de map een maand niet gebruikt.

> **Dit houdt de afscherming niet tegen:** lezen en het internet. Windows kan die niet voor één programma dichtzetten. De app weigert wel een commando dat een plek met sleutels, wachtwoorden, browserprofielen of mail noemt (zoals `.ssh`), maar een script kan daar omheen. Lees dus wat je toestaat.

Een aantal dingen werkt niet binnen de afscherming: `winget`, `ping`, apps uit de Microsoft Store, en Git Bash zolang je zelf een venster van Git Bash open hebt. Doe die zelf in Terminal, of zet onder Instellingen → Werkmap **Voer commando's afgeschermd uit** uit. Wat een commando met `npm install -g` of `pip install --user` installeert, komt in een map van WinAIMagic: de volgende commando's vinden het, je eigen Terminal niet.

In sommige mappen kan het niet: je hele gebruikersmap, een hele schijf, een netwerkschijf, een map met de gegevens van WinAIMagic, of een map met meer dan 200.000 bestanden. Commando's draaien daar zonder afscherming; de uitkomst van het commando en de instellingen zeggen dat.

## Bestanden terugzetten
Voor en na elke stap die bestanden wijzigt, bewaart de app een momentopname van de werkmap. Onder het antwoord staat wat er veranderde: klik op een bestand voor de regels, en op **Zet alles terug** om de map terug te brengen naar hoe hij was. Klap een stap open om alleen die stap terug te zetten.
- Alleen de bestanden van die stappen gaan terug; wat je zelf in andere bestanden deed, blijft staan. Heb je een bestand daarna nog veranderd, dan zegt de app dat eerst. Met **Maak ongedaan** draai je het terugzetten weer om.
- De eerste keer in een map leest de app alle bestanden: ongeveer een seconde per duizend bestanden. Daarna kost het een fractie van een seconde per stap.
- De momentopnamen staan in een opslag van de app, los van je eigen git, en blijven 30 dagen. Uitzetten of wissen kan onder Instellingen → Werkmap.
- Niet bewaard: bestanden boven 50 MB en mappen die een build of installatie opnieuw maakt (zoals `node_modules`, `.venv`, en `bin` en `obj` van een .NET-project). Rond een commando is er geen momentopname als de werkmap een hele schijf of je hele gebruikersmap is, of meer dan 20.000 bestanden of 1 GB bevat; dat staat dan onder het antwoord.

## Programma's die blijven draaien
Een commando kan iets starten dat blijft draaien, zoals een testserver of een spel. Zo stapelt dat niet op:
- **Zonder venster** (een server) stopt het als het model in hetzelfde gesprek een volgend programma start, als je het gesprek verwijdert, en als je de app afsluit.
- **Met een venster** (een spel, een editor) is het van jou en blijft het open, ook als je de app afsluit. Alleen als het model hetzelfde programma opnieuw start, komt dat ervoor in de plaats.
- **In de Studio** stopt alles wat een agent achterliet, ook met een venster, zodra zijn taak klaar is.

## WINAIMAGIC.md: notities en wat het model leert
- Zet in de werkmap een bestand **WINAIMAGIC.md** met wat het model over die map moet weten, zoals hoe je een project bouwt. Een nieuw gesprek leest het bij zijn eerste bericht.
- Een gesprek houdt de notities zoals ze waren toen het begon. Zo hoeft het model een lang gesprek niet opnieuw te lezen als er een les bij komt. Een wijziging geldt voor nieuwe gesprekken, en voor een lopend gesprek nadat het is samengevat. Wil je dat het model iets nu meteen weet, zeg het dan in de chat.
- Na een taak van een paar stappen schrijft het model onder *Geleerd* wat werkte en wat niet, zodat het die fout niet nog eens maakt. Dat kun je uitzetten onder Instellingen → Werkmap → Lange taken.

## Goed om te weten
- Een commando dat te lang duurt, wordt na de time-out gestopt, met alles wat het startte. Programma's met een venster blijven open.
- Commando's in de werkmap krijgen geen beheerdersrechten. Voor instellingen van Windows is er *Systeembeheer*.
- Zonder ontwikkeltools (zoals Python of Git) zegt de app het model dat ze ontbreken.
