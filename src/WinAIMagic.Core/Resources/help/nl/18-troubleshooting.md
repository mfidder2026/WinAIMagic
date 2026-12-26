---
title: Problemen oplossen
icon: Repair
keywords: probleem fout werkt niet traag start niet startte niet vastgelopen geheugen VRAM download mislukt Defender UAC log logboek logbestand accu lader energiebesparing warmte foutmelding NVIDIA-pakket DLL
---
## De engine start niet
- Bovenin staat dan **startte niet** met de reden; wijs ernaar voor de hele melding. Het **Logboek** in de zijbalk (het pictogram wordt roze) zegt wat er misging en waarom, en toont de logbestanden.
- Open **Systeem** en kijk wat er oranje staat; meestal staat er een knop bij. Heeft de pc een NVIDIA-kaart, dan installeert Systeem ook het NVIDIA-pakket: zonder dat draait een model in de beperkte modus.
- Houdt Windows Defender de engine tegen, dan opent **Open Windows-beveiliging** het juiste scherm.
- Sluit grote programma's en games, en kies zo nodig een kleiner model.

## Schrijven is traag
- Kijk onder **Live** of er veel van de SSD wordt gelezen, en of het VRAM vol is. Dan past het model niet helemaal: kies een compact model of sluit andere programma's.
- Een te klein wisselbestand maakt de engine veel trager: **Systeem** zegt het en biedt **Stel in**.
- Zet **Denken** op laag of uit voor eenvoudige vragen.
- Staat er een oranje regel boven het invoerveld, dan houdt iets buiten de app het model op, en staat erbij wat je eraan doet: een ander programma op de videokaart, een vol werkgeheugen, de accu of een te zwakke lader, energiebesparing, of een processor die minder mag of kan. Staat WinAIMagic niet op de voorgrond, dan krijg je er één melding van. De temperatuur van de videokaart leest de app niet.
- Een lange context maakt het prompt lezen trager. Begin een nieuw gesprek, of laat het gesprek samenvatten.

## Het model stopt halverwege of herhaalt zich
Zeg "ga door", of geef een aanwijzing. Bij werk in een map helpt een korte notitie in WINAIMAGIC.md.

## Een download mislukt
Druk nog eens op **Download**: de download gaat verder waar hij was. Zegt de kaart dat er een nieuwere versie is, gebruik dan **Update**. Kwam een bestand beschadigd binnen, dan haalt **Download** dat bestand opnieuw op.

## Gesprekken of taken konden niet worden gelezen
De app begint dan leeg en gooit niets weg: het oude bestand staat ernaast met `.bad` achter zijn naam. De melding noemt de plek.

## Een systeemwijziging is niet gelukt
- Het model zegt na afloop welke stap mislukte; dat staat ook bij de stappen in het gesprek.
- Vraag het model om de wijziging ongedaan te maken: dan gaan de stappen terug die wel zijn uitgevoerd.
- Heb je de vraag van Windows (UAC) met Nee beantwoord, dan is er niets gewijzigd.

## De vraag van Windows (UAC) verschijnt niet
Hij kan achter het venster van WinAIMagic staan. Kijk in de taakbalk, of druk op Alt+Tab.

## Het Logboek
**Logboek** in de zijbalk heeft twee delen.
- **Nu**: wat er op dit moment misgaat, in gewone woorden. Een model dat niet startte, met de reden en **Opnieuw**; een afbeelding of spraak die niet lukte; en welke engine de app koos. Staat daar dat het NVIDIA-pakket ontbreekt, dan brengt **Naar Systeem** je naar de knop die het installeert.
- **Logbestanden**: wat de engines en de app opschrijven, per onderdeel (model, snel model, beeld, spraak, Studio, app). **App** zegt per regel wat de app deed en wat er misging; **App, details** heeft de volledige foutmeldingen. Elke regel heeft een pictogram: een rood kruis voor een fout, een oranje driehoek voor een waarschuwing, een terminal voor het commando waarmee de engine startte, en een i voor een regel van de app zelf. Het aantal fouten staat op elk tabblad. Terwijl een model laadt, komen nieuwe regels er vanzelf onder.

Met **Alleen fouten en waarschuwingen** zie je alleen wat telt. De kopieerknop zet de regels op het klembord, om te delen; de bestandsknop en **Open map** openen de volledige logbestanden.

- **Vorige keer** toont het logbestand van de vorige keer dat dat onderdeel draaide, als dat er nog is. Dat helpt als de engine stopte en al opnieuw gestart is.
- **Bewaar alle logs…** zet alle logbestanden in één zip, met een regel over de app en de pc. Er staan mapnamen van je pc in; kijk hem na voordat je hem deelt.

## Nog steeds vast?
Kopieer de melding uit het **Logboek**, open **Vergelijken → Exporteer meting**, of kijk in `%LOCALAPPDATA%\WinAIMagic\engine.log`.
