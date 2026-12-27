# WinAIMagic

**Lokale AI op je eigen Windows 11-pc. Een gewone laptop is genoeg om te beginnen.** Geen abonnement, geen account, geen opdrachtregel. Je gesprekken blijven op je computer.

[**Download voor Windows 11**](https://github.com/mfidder2026/WinAIMagic/releases/latest) · [English](../README.md)

![Een gesprek met Ling-3.0-tiny op een laptopprocessor zonder videokaart](screenshots/chat.png)

*Een echt antwoord van een model van 5 GB op een laptopprocessor (AMD Ryzen 9 4900H), zonder videokaart: 24 tokens per seconde, sneller dan de meeste mensen lezen.*

WinAIMagic is één app die een AI-model downloadt, start en je ermee laat werken: chatten, bestanden maken in een map, Word-documenten schrijven, afbeeldingen maken. Kleine modellen draaien op een laptop. Heel grote starten ook: wat niet in de videokaart en het geheugen past, komt van de SSD. Dat is langzamer, maar het werkt.

## Installeren in vijf minuten

1. **[Download WinAIMagic-Setup](https://github.com/mfidder2026/WinAIMagic/releases/latest)** (174 MB) en start het bestand. Beheerdersrechten zijn niet nodig.
2. Windows kan een blauwe SmartScreen-waarschuwing tonen, omdat de setup nog niet ondertekend is. Kies **Meer informatie** en dan **Toch uitvoeren**. Met de `.sha256` naast de download kun je het bestand controleren.
3. Open **Modellen**, kies een model en druk op **Download**. Begin op een laptop met **Ling-3.0-tiny Q4** (5 GB).
4. Druk op **Start dit model** en stel je eerste vraag.

**Met een NVIDIA-kaart:** open **Systeem**, installeer het NVIDIA-pakket (1,7 GB) en start de app opnieuw. Zonder pakket gebruikt de app de processor of Vulkan.

**Zonder installatie:** `WinAIMagic-Portable` op de [releasepagina](https://github.com/mfidder2026/WinAIMagic/releases/latest) draait vanuit een map of vanaf een USB-schijf.

Een nieuwere setup installeert over een oudere versie heen en houdt je instellingen, gesprekken en modellen.

## Welk model past bij mijn pc?

| Jouw pc | Begin met | Download |
|---|---|---|
| Laptop met 8 GB RAM | **Ling-3.0-tiny Q4** | 5 GB |
| Laptop met 16 GB RAM | **Ling-3.0-tiny Q4** voor snelheid, **Ministral-3-8B Q4** bekijkt ook afbeeldingen | elk 5 GB |
| 32 GB RAM | **Qwen4-35B-A3B Q4**: een groter model, langzamer, bekijkt ook afbeeldingen | 36 GB |
| Videokaart van 16 GB | **Qwen3.6-35B-A3B Q4** | 22 GB |
| 64 GB RAM | **Mistral-5-Nano Q4** (nieuw, door ons nog niet op een pc gedraaid) | 53 GB |
| 128 GB RAM en een videokaart | **GLM-5.3-Flash Compact 24** | 95 GB |

De pagina Modellen toont bij elk model of het in het geheugen van je pc past of van de SSD streamt. Alle modellen en licenties staan in de [Engelse README](../README.md#models).

![De pagina Modellen](screenshots/models.png)

## Wat je ermee kunt

**Laat het werken in een map.** Het model leest en schrijft bestanden en voert commando's uit, na jouw goedkeuring. Commando's kunnen alleen in die map bestanden wijzigen, en onder elk antwoord zet je een wijziging weer terug.

![Qwen4-35B maakte een kleine website in een werkmap, op een pc zonder videokaart](screenshots/work-folder.png)

*De pagina die het maakte, op dezelfde pc zonder videokaart. Van vraag tot bestand duurde ongeveer 5 minuten.*

![De website van de bakkerij](screenshots/bakery.png)

**Neem een gesprek op.** Je krijgt een transcript met sprekers, en een verslag met hoofdstukken, besluiten, acties en open vragen. Het geluid en de tekst blijven op deze pc.

![Het verslag van een opname, geschreven door Qwen4-35B op een pc zonder videokaart](screenshots/recording-report.png)

![Het transcript van dezelfde opname](screenshots/recording-transcript.png)

*Een verzonnen gesprek, ingesproken door drie stemmen van Windows; twee die op elkaar lijken werden als één spreker gehoord. Door ons nog niet geprobeerd met echte mensen of een microfoon. Vergelijk het verslag met het transcript voor je erop vertrouwt.*

**Zie wat je pc doet.** Snelheid, processor, geheugen en SSD, live.

![De pagina Live terwijl een model schrijft](screenshots/live.png)

**Geef een project aan een team.** In de Studio verdeelt een regisseur het werk over een ontwerper, een programmeur, een tester en een reviewer, allemaal op jouw pc. Daar is een sterk model voor nodig; een klein laptopmodel is niet genoeg.

![De Studio](screenshots/studio.png)

Ook: Word-documenten in je eigen huisstijl, afbeeldingen maken, taken op een vast moment, zoeken in alle gesprekken, delen met collega's of je telefoon, connectors (MCP), Telegram, Outlook, spraak en een lokale API. Alles staat in [FEATURES.nl.md](FEATURES.nl.md).

## Hoe snel is het?

| Pc | Model | Schrijven |
|---|---|---|
| Laptopprocessor (Ryzen 9 4900H, 32 GB), geen videokaart | Ling-3.0-tiny Q4 | **27,7 tok/s** |
| Dezelfde pc | Qwen4-35B-A3B Q4 | **7,9 tok/s** |
| Desktop met RTX 5060 Ti 16 GB, 128 GB | Ministral-3-8B Q4 | **68,0 tok/s** |
| Dezelfde desktop | Qwen3.6-35B-A3B Q4 | **39,5 tok/s** |
| Dezelfde desktop | GLM-5.3-Flash Compact 24 (321B) | **8,9 tok/s** |

Gemeten met **Vergelijken** in de app. De eerste pc is een mini-pc met een laptopprocessor. De eerste vraag in een gesprek duurt langer, omdat het model eerst de instructies van de app leest: met Ling op die pc ongeveer 40 seconden. Alle metingen staan in [SPEED.nl.md](SPEED.nl.md).

## Goed om te weten

- **Een klein model maakt fouten.** Ling is snel en handig voor teksten en eenvoudige vragen, maar controleer feiten.
- **Wat gaat er naar buiten:** zoekopdrachten als je web zoeken aanzet, modeldownloads, en diensten die je zelf koppelt. Er is geen telemetrie.
- **Delen staat uit** tot jij het aanzet. Het gaat onversleuteld over je eigen netwerk, dus gebruik het op een netwerk dat je vertrouwt. Wat een collega in de gedeelde chat vraagt, kan geen webadressen op je pc of in je eigen netwerk openen. Vanaf versie 1.14.57 kan een collega in een map die je deelt bestanden lezen en schrijven, maar geen commando's uitvoeren.
- **Nog niet door ons getest:** het nieuwste NVIDIA-pakket (ongewijzigd sinds 1.14.54) op een NVIDIA-kaart, AMD-kaarten, en de echte modellen Mistral 5 en Glimmer. Welke pc die aankan, is berekend.
- **De setup** is niet ondertekend en nog niet getest op een schone pc. De cluster is alleen getest met een helper op dezelfde pc.
- API-sleutels zijn versleuteld voor je Windows-account: op een andere pc vul je ze opnieuw in.
- Het scherm **Systeem** laat zien wat je pc nog nodig heeft, zoals een groter wisselbestand.

Zie [PARITY.md](PARITY.md) voor wat nog openstaat.
