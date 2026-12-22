---
title: Studio: een team van agents
icon: Team
keywords: studio team agents agent regisseur ontwerper programmeur vormgever tester reviewer c64 commodore spel website project tegelijk parallel tweede model review kwaliteit controle les poging git
---
In de **Studio** maakt een team van agents samen een project in een map: een spel, een website, een programma. Elke agent is een gesprek van zichzelf, en meerdere werken tegelijk.

## Het team
- De **regisseur** verdeelt het werk en bewaakt de kwaliteit. Hij schrijft zelf geen code.
- De **ontwerper** schrijft DESIGN.md: wat het wordt, wie welke bestanden krijgt, de rondes en een genummerde lijst **Klaar als**.
- De **programmeur** schrijft de code en bouwt tot er geen fouten meer zijn.
- **Vormgeving & geluid** maakt figuren, plaatjes (met het beeldmodel) en muziek.
- De **tester** draait het project en schrijft per controle PASS of FAIL in TESTREPORT.md.
- De **reviewer** leest de code na op echte fouten en schrijft REVIEW.md.

Pas als elke controle PASS is en de reviewer geen fout meer vindt, is het af. Elke ronde die bouwt, legt de regisseur vast met git.

## Een project starten
1. Kies **Studio** in de zijbalk.
2. Kies een map en beschrijf wat het team maakt, zo precies als je kunt.
3. Klik **Start de studio**.

Onder het project zie je wat iedereen nu doet, welke controles geslaagd zijn, de lessen en de rondes. In de zijbalk staan de agents ingesprongen onder hun regisseur. Klik erop om het gesprek te lezen of iets te zeggen. **Stop alles** stopt het hele team, **Ga door** laat de regisseur verder gaan waar hij was.

## Leren en controleren
- **Lessen**: elke fout wordt een regel in LESSONS.md, en elke nieuwe agent krijgt die bij zijn taak. Lessen die voor elk project gelden, staan onder **Team en modellen**.
- **Vaste controle**: een commando dat met 0 eindigt als het werk klopt, bijvoorbeeld `.\build.ps1`. De app draait het zelf na elke agent die iets veranderde.
- **Pogingen**: een lastige stap laat de regisseur door twee of drie agents tegelijk proberen, elk in een eigen kopie van het project (een git-worktree). De beste blijft. Hiervoor moet git op de pc staan.

## Twee modellen
Onder **Team en modellen** kies je op welk model het team draait en hoeveel agents tegelijk werken (2 tot 6). Dat model is ook het model van de chat. Het moet helemaal in VRAM + RAM passen: een model dat van de SSD streamt of op de hoofdengine draait, doet het werk van het team een voor een. Meer agents tegelijk betekent dat elke agent een kleinere context krijgt.

Het **tweede model** draait op een eigen engine ernaast en maakt andere fouten dan het team; dat is wat een ontwerp en een review nodig hebben. In de lijst staan alleen modellen die er nog bij passen. Past het niet op de videokaart, dan rekent het op de processor. Dat is trager, maar het team merkt er weinig van.

Met een **beeldmodel** tekenen de agents figuren. De app maakt er zelf een sprite van, ook voor de Commodore 64.

## Wat het team mag
Met **Agents werken zonder te vragen in de projectmap** werkt het team door als je weg bent: schrijven en commando's in die map gaan dan zonder kaart. Wat je onder Instellingen → Werkmap verbiedt, blijft verboden. Zet je het uit, dan vraagt elke agent het jou op een kaart. Het geheugen, je mail en je programma's zijn voor de agents niet beschikbaar.

Bijsturen doe je in het gesprek van de regisseur, of in `WINAIMAGIC.md` in de projectmap: elke agent leest jouw notities bij zijn volgende stap, ook als hij al bezig is. Werkt een agent lang door, dan hoort de regisseur wat hij doet. Loopt hij in rondjes, dan stopt de regisseur hem en geeft hij een kleinere taak aan een nieuwe agent.

## De rollen aanpassen
Elke rol is een Markdown-bestand (knop **Rollen bewerken…**). Bovenaan staan de naam, het model (`team` of `review`) en de bestanden die de rol mag schrijven; daaronder de instructies. Een eigen rol voeg je toe met een nieuw bestand.
