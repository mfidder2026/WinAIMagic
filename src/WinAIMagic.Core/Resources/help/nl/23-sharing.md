---
title: Delen en je eigen telefoon
icon: Share
keywords: delen collega netwerk chatpagina toegangscode browser VS Code Continue Cline poort 8090 firewall map logo naam telefoon tailscale wifi wi-fi QR koppelen koppelcode verbonden wereldbol
---
Onder **Instellingen → Delen** stel je het model van deze pc beschikbaar op je eigen netwerk. Dat kan op drie manieren: een chatpagina voor collega's, een adres voor programma's zoals VS Code, en je eigen telefoon. Alles staat uit tot jij het aanzet.

## Een chatpagina voor collega's
1. Zet **Delen op het netwerk** aan.
2. Windows vraagt eenmalig of WinAIMagic verbindingen mag ontvangen. Kies **Toestaan**, anders komt niemand erbij.
3. Geef je collega het adres en de **toegangscode**. De pagina werkt in elke browser.

Een collega kan daar vragen stellen, op het web laten zoeken, en bestanden en afbeeldingen meegeven. Elke browser ziet alleen zijn eigen gesprekken. Ze staan op deze pc: jij ziet ze allemaal in de zijbalk, met een wereldbol.

Verzoeken wachten op hun beurt, net als je eigen gesprekken. Is het model niet geladen, dan laadt het bij de eerste vraag. Na tien verkeerde codes vanaf één adres gaat de deur voor dat adres tien minuten dicht. Met **Nieuwe code…** vervalt de oude code meteen.

Onder **Naam en logo** geef je de pagina een eigen naam en een eigen logo. Die staan op het inlogscherm, in de zijbalk van de pagina en op het tabblad.

## Gedeelde mappen
Een collega kan met het model in een map werken als jij die deelt bij **Gedeelde mappen**. Hij kiest zo'n map, of een map daarbinnen. Het model leest en schrijft daar bestanden. Elk bestand dat het schrijft, keurt de collega eerst goed in de browser, ook als jij schrijven voor jezelf hebt toegestaan. Staat een recht bij jou op Weigeren, dan blijft het nee.

**Commando's uitvoeren kan in de gedeelde chat niet**, ook niet met goedkeuring: een commando draait als jouw gebruiker en kan bij andere apparaten in je netwerk. Dat geldt ook als jij zelf verdergaat in een gesprek van een collega. Moet er iets uitgevoerd worden, begin dan zelf een nieuw gesprek in die map.

> Wie de code heeft, kan alles in een gedeelde map lezen en wijzigen. Geef hem alleen aan mensen die je vertrouwt. Kijk een script of programma uit zo'n map na voordat jij het start, of voordat je er het model of de Studio mee laat werken: wat jij start, draait met jouw rechten.

Je mail, programma's, systeeminstellingen, taken en connectors zijn op de chatpagina niet te gebruiken. Staat de browser voor het model aan, dan krijgt een collega een apart privévenster, zonder jouw aanmeldingen. Dat venster en het lezen van webpagina's openen alleen adressen op internet: niet deze pc, je router of je NAS. Je systeemprompt en je algemene notities (WINAIMAGIC.md) gelden wel in elk gesprek, ook dat van een collega: zet er niets geheims in. Een gesprek van een collega schrijft er zelf niets bij.

## VS Code en andere programma's
Het adres `http://<adres van deze pc>:8090/v1` is OpenAI-compatibel. De toegangscode is de API-sleutel. Gebruik in VS Code bijvoorbeeld de extensie Continue of Cline. De instellingen tonen het adres, het model en een kant-en-klare `config.yaml` voor Continue, elk met een knop **Kopieer**. Een afbeelding stuurt een programma mee in het verzoek zelf; een adres van een afbeelding haalt de pc niet op.

## Je eigen telefoon
Op je telefoon krijg je al je eigen gesprekken, met hetzelfde gereedschap en dezelfde goedkeuringen als op de pc. Een bericht dat je stuurt terwijl het model werkt, gaat mee met zijn volgende stap.

1. Installeer **Tailscale** op deze pc en op je telefoon, en meld je op beide aan met hetzelfde account. Dat is een versleutelde verbinding tussen je eigen apparaten, thuis en onderweg.
2. Zet **Bedienen vanaf je telefoon** aan en klik op **Koppel een telefoon…**.
3. Scan de QR-code met de camera van je telefoon. Of open het adres, tik op **Koppel je telefoon** en vul de code in.

De koppelcode werkt één keer, tien minuten lang. Je telefoon krijgt een eigen sleutel; de pc bewaart daar alleen een controlegetal van. Met **Ontkoppel** sluit je een telefoon weer buiten.

Zonder Tailscale kan het ook, met **Ook via Wi-Fi, zonder Tailscale**. Dan werkt je telefoon alleen op hetzelfde netwerk als de pc, en is de verbinding niet versleuteld: wie op dat netwerk meekijkt, kan de sleutel zien. Doe dit alleen op je eigen netwerk thuis. Je telefoon onthoudt de koppeling per adres.

Wat beheerdersrechten nodig heeft, keur je altijd op de pc zelf goed.

## Wie is er verbonden?
Naast de naam WinAIMagic in de zijbalk staat een groen teken zolang iemand de pagina, je telefoon of een programma gebruikt. Houd de muis erop om te zien wie; een klik opent deze instellingen. Wie 20 seconden niets vraagt, telt niet meer mee.

## Als het niet werkt
- **De pagina opent niet**: probeer het andere adres. Kijk in Windows-beveiliging → Firewall en netwerkbeveiliging → Een app door de firewall toestaan of WinAIMagic erbij staat, voor het soort netwerk waar je op zit.
- **De pc slaapt**: dan is hij niet te bereiken. Zolang het model geladen is, blijft de pc wakker; daarna gelden je energie-instellingen van Windows.
- **Het venster is dicht**: WinAIMagic blijft rechtsonder in het systeemvak staan en gaat door met delen (Instellingen → Taken → Op de achtergrond).
- **"Poort 8090 is niet vrij"**: een ander programma gebruikt die poort. Kies een andere en geef het nieuwe adres door.
- Het **Logboek** noemt elke vraag onder "Delen", zonder de code.
