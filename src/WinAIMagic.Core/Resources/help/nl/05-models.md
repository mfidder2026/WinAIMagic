---
title: Modellen
icon: Library
keywords: model downloaden compact Q4 MTP geheugen VRAM RAM SSD streamen update verwijderen snel zwaar start starten stoppen afbeeldingen modelmap herhaalde tekst ngram
---
## Welk model?
Een groot model hoeft hier niet helemaal in het geheugen te passen. Elke kaart zegt voor deze pc:
- **Past in VRAM + RAM**: alles staat op de videokaart en in het werkgeheugen. De snelle keuze.
- **Streamt van SSD**: wat niet past, komt tijdens het schrijven van de SSD. Dat werkt, maar is trager; een snelle NVMe-schijf helpt.

**Systeem** raadt het model aan dat het best bij deze pc past.

| Soort | Kenmerk |
|---|---|
| **Compact** | Kleiner gemaakt, zodat meer ervan in VRAM + RAM past. |
| **Q4** | Dichter bij de originele gewichten, maar groter: de meest gebruikte experts staan op de videokaart, de rest in het RAM of op de SSD. |
| **MTP** | GLM en Qwen raden de volgende tokens vooraf; dezelfde antwoorden, sneller schrijven. Alleen met een videokaart: op de processor alleen maakte het gewone tekst langzamer. Aan/uit onder Instellingen → Engine. Daaronder **Herhaalde tekst sneller schrijven**: tekst die al in het gesprek staat, zoals code die het model aanpast, schrijft het in grote stukken tegelijk, ook bij de modellen zonder MTP (DeepSeek, Qwen3.6, Ministral, Ling), zolang het model helemaal in VRAM en RAM past. |

**Qwen4-35B-A3B** is er in twee maten: de **Q4** en de kleinere **IQ4_XS**, die bijna even goed antwoordt. De kleinere is er voor een pc met weinig geheugen: zonder videokaart en met 32 GB RAM past hij met een lang gesprek (65.536 tokens) helemaal in het geheugen, de Q4 daar alleen met een kort (8.192). Met een kaart van 8 GB en 24 GB RAM past hij ook, en streamt de Q4 van de SSD. Dit is berekend, niet gemeten. Heb je meer geheugen, kies dan de Q4.

**Mistral 5** (Mistral, december 2026) is er in drie maten, allemaal voorlopige versies van Mistral die ook afbeeldingen lezen. **Mistral-5-Nano Q4** (53 GB) past vanaf 64 GB RAM. **Mistral-5-Nano Compact** is hetzelfde model met kleinere experts (27 GB) en past met 32 GB RAM en een videokaart. **Mistral-5-Flash Compact** is veel groter (118 GB) en past vanaf 128 GB RAM; op minder streamt het van de SSD. Mistral 5 kan niet zonder nadenken: met **nadenken uit** denkt het kort na en antwoordt dan. **Normaal** en **Hoog** zijn voor dit model hetzelfde.

**Muse-Glimmer-1.5-30B Q4** (Meta, december 2026) gebruikt al zijn gewichten bij elk woord en is daarom vooral iets voor een videokaart van 24 GB of meer. Op een kleinere kaart rekent een deel op de processor, met een kort gesprek (8.192 tokens). Het leest hier alleen tekst. Ook Glimmer denkt met **nadenken uit** nog kort na.

Wat past is voor deze modellen berekend, niet gemeten.

## Twee engines
De **hoofdengine** verdeelt een groot model over VRAM, RAM en SSD. De **tweede engine** draait kleinere modellen, het snelle model en de beperkte modus op een pc met weinig VRAM.

## Knoppen op een kaart
- **Download**: gaat verder na een onderbreking, en elk bestand wordt gecontroleerd (sha256).
- **Controleer op update**: kijkt in een paar seconden of er een nieuwere versie is, zonder het model te lezen. Een update begint meteen.
- **Update**: verschijnt als er een nieuwere versie is; downloadt alleen de bestanden die anders zijn.
- **Start dit model**: laadt het model om mee te chatten; een ander model dat draait, stopt eerst. Draait het, dan staat er **Stop**. Bovenaan start je met de knop met de modelnaam ook elk gedownload model, op elke pagina.
- **Snel**: het model voor klein werk in Documenten en Beeld.
- **Afbeeldingen**: het model voor Beeld.
- **Verwijder model**: maakt de schijfruimte vrij (stop het model eerst).

## Modelmap
Standaard staan de modellen in `%LOCALAPPDATA%\WinAIMagic\models`, of in de map die je in de setup koos. Een andere map, ook op een andere schijf, kies je onder Modellen → Modelmap → **Kies map…**. De modellen gaan mee, zonder opnieuw te downloaden.
