---
title: Privacy en veiligheid
icon: Lock
keywords: privacy veiligheid lokaal cloud gegevens wachtwoord sleutel prompt-injectie UAC
---
- **Alles lokaal**: het model draait op deze pc. Je gesprekken, bestanden en documenten gaan niet naar een AI-dienst.
- **Wat wel naar internet gaat**: zoekvragen en webpagina's (alleen als **Web** aan staat), het downloaden van modellen, en wat jij zelf deelt met **Deel op GitHub**.
- **Rechten**: in een werkmap, en bij systeembeheer, bepaal jij wat het model zonder te vragen mag.
- **Commando's**: een commando van het model kan alleen in de werkmap schrijven; Windows bewaakt dat. Lezen en het internet kan Windows niet dichtzetten: een commando kan bestanden lezen die jij ook kunt lezen (zie *Werken in een map*).
- **Wachtwoorden en sleutels**: de app vraagt nooit om je wachtwoord. Zijn beheerdersrechten nodig, dan vraagt Windows zelf om toestemming (UAC). API-sleutels staan versleuteld in de instellingen.
- **Prompt-injectie**: een webpagina of bestand kan tekst bevatten die het model probeert te sturen. Daarom keur je wijzigingen zelf goed, en geeft de app een waarschuwing als een plan volgt op het lezen van het web, de browser of je mail; ook "altijd toestaan" geldt dan niet voor systeembeheer.
- **Geheugen en zoeken**: wat het model onthoudt (als je dat aanzet) staat in leesbare bestanden op deze pc, en de zoekindex over je gesprekken ook. Ze gaan nergens heen.
- **Netwerk**: de API en cluster-helpers luisteren standaard alleen op deze pc of op de directe kabel.
- **Connectors**: een connector op internet stuurt wat het model meegeeft naar die dienst; een connector op deze pc niet. Tokens staan in Windows Referentiebeheer.
- **Taken**: een taak of heartbeat werkt met dezelfde rechten als een gesprek. Een wijziging wacht altijd op jouw goedkeuring, ook als je er niet bij bent.
- **Telegram**: je berichten en de antwoorden gaan via de servers van Telegram, niet versleuteld van begin tot eind. Alleen gekoppelde accounts krijgen antwoord; de token staat in Windows Referentiebeheer. Het model en je bestanden blijven op de pc.
- **Agent**: e-mail, de browser, programma's en spraak staan standaard uit. Mail blijft in Outlook; het browservenster heeft eigen cookies; voorlezen en inspreken gebeuren op deze pc: het spraakmodel verstaat je hier, ook spraakberichten uit Telegram. Versturen, kopen en verwijderen vragen elke keer.
- **Opnames**: het geluid, de teksten en verslagen blijven op deze pc. Ze gaan alleen naar een model dat hier zelf draait, en niet naar de chat, de telefoon, Telegram of een cluster. Bij een online gesprek neemt de app ook het geluid van Teams, Zoom of een andere app op, alleen als jij de opname start. Zet je de vraag om op te nemen aan, dan kijkt de app welke app de microfoon gebruikt: geen venstertitels, en alleen de naam van de app komt met de tijd in het logboek. Vertel iedereen dat je opneemt.
- **Delen**: staat standaard uit. Zet je het aan, dan luistert WinAIMagic op je eigen netwerk, op een eigen poort en met een toegangscode. De verbinding is niet versleuteld, dus deel alleen op een netwerk dat je vertrouwt. De gesprekken van collega's staan op deze pc. Je telefoon komt binnen via Tailscale (versleuteld), en via Wi-Fi alleen als je dat aanzet; de pc bewaart van zijn sleutel alleen een controlegetal.
- **Gedeelde chat**: wie via de chatpagina meepraat, kan met zoeken, lezen en de browser van het model geen adressen op deze pc of in je eigen netwerk openen, ook niet via een omleiding. Een afbeelding van internet staat er als link, zodat hij niet ongevraagd wordt opgehaald. Commando's uitvoeren kan daar niet; bestanden lezen en schrijven in een gedeelde map wel, dus kijk een script daaruit na voordat je het start (zie *Delen en je eigen telefoon*).
