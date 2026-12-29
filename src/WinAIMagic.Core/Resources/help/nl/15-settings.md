---
title: Instellingen
icon: Settings
keywords: instellingen geheugen gesprek bewaren taal voorkeuren context vision MTP poort adres VRAM-reserve wisselbestand backend systeembeheer skills connectors taken heartbeat systeemvak opstarten herhaalde tekst ngram
---
Open de instellingen met het tandwiel rechtsboven. Links staan de onderdelen; een keuze geldt meteen, en de app onthoudt welk onderdeel open stond.

## Chat
- **Taal**: Nederlands, Engels, Duits of Frans. Het model krijgt zijn instructies in dezelfde taal. De hulp is er in het Nederlands en het Engels.
- **Antwoorden**: denkniveau, maximaal nadenken, temperatuur, systeemprompt, en algemene notities (WINAIMAGIC.md).
- **Web zoeken**: een eigen Brave Search-sleutel.

## Geheugen
Of het model dingen onthoudt over gesprekken heen, en wat het onthield: aanpassen, vergeten, of de map openen (zie *Chatten*). Staat standaard uit.

## Werkmap
- **Bestanden en commando's in de werkmap** aan/uit, de **map voor een nieuw gesprek**, en de rechten L S U.
- **Afscherming van commando's** en **Bestanden terugzetten**: of een commando alleen in de werkmap mag schrijven, en of de app bewaart wat een stap wijzigt (zie *Werken in een map*). Beide staan standaard aan.
- **Lange taken**: bewaren wat het model leert, en doorgaan zonder te pauzeren. Zonder die keuze stopt het model na 200 stappen en vraagt het of het door mag.

## Engine
- **Context**: van 32K tot 1M tokens. Meer context kost meer geheugen.
- **Afbeeldingen (vision)**, **MTP**, **Herhaalde tekst sneller schrijven** (tekst die al in het gesprek staat, zoals code die het model aanpast, in grote stukken tegelijk; met of zonder MTP, als het model helemaal in VRAM en RAM past), **Experts overslaan** (GLM), **Engine starten bij openen app**, **Bewegende achtergrond**.
- **Gesprekken in de engine bewaren** (standaard aan): wat de engine van een gesprek gelezen heeft, gaat naar de SSD zodra een ander gesprek, een taak of Documenten het model krijgt, na elk antwoord, en als de engine stopt. Ga je later verder, ook na een herstart, dan leest het model dat gesprek niet opnieuw. Bij een groot model scheelt dat minuten. Een lang gesprek neemt een paar honderd MB tot ruim een GB. Het neemt hooguit 40 GB (en nooit meer dan een tiende van de vrije schijf); de oudste gaan eerst, en een verwijderd gesprek neemt het zijne mee. Ook het vaste begin van elk gesprek (de instructies en het gereedschap) blijft bewaard, als het model op de tweede engine draait: de app leest het zodra het model geladen is, zodat je eerste vraag meteen aan de beurt is. Dat begin verandert elke dag en als je instellingen, map of skills wijzigt; hooguit zes blijven staan, elk een paar honderd MB. **Wis** maakt de ruimte meteen vrij. Niet bij een cluster.
- **Videokaart**: de VRAM-reserve, het wisselbestand en de engine-backend.
- **Server**: adres, poort en API-sleutel (zie *Lokale API*). Staat het adres open voor het netwerk zonder sleutel, dan waarschuwt de app.

## Systeembeheer
**Skills** en **Deze pc**: of het model deze pc mag bekijken en instellen, en de rechten om het systeem te lezen en te wijzigen. Ze staan standaard aan. De ? daar opent *Systeembeheer*.

## Connectors
Gereedschap van andere programma's en diensten, met rechten per connector (zie *Connectors*).

## Taken
De **heartbeat** (aan of uit, hoe vaak, tussen welke uren, en of het model ervoor mag laden), **Op de achtergrond** (in het systeemvak blijven, het model stoppen als het venster dichtgaat, opstarten met Windows) en of het model na een taak weer stopt (zie *Taken en heartbeat*).

## Delen
Een chatpagina voor collega's, een adres voor VS Code, gedeelde mappen, en je eigen telefoon (zie *Delen en je eigen telefoon*).
