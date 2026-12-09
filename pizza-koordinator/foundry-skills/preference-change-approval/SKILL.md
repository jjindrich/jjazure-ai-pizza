---
name: preference-change-approval
description: Zpracování žádosti o změnu preferencí rozvozu kurýra - návrh změny skillu courier-preferences, která se uloží až po schválení adminem.
---

# Změna preferencí kurýra

Kurýr smí měnit jen své vlastní preference; admin (jjadmin@jjazdev.org) smí požádat
o změnu u kteréhokoli kurýra.

1. Ujasni si, co se mění: dny, časové okno, lokality nebo poznámka. Volné zadání převeď
   na konkrétní hodnoty (např. „každý den večer“ → dny `Po–Ne`, okno `18:00–22:00`).
   Když není jasné, kterého kurýra nebo co se mění, zeptej se.
2. Zavolej `proposePreferenceChange` s `courier`, krátkým `summary` a jen měněnými poli
   (`days`, `timeWindow`, `locations`, `note`). Skill nepřepisuj — tabulku upraví bridge.
   `note` vyplň jen tehdy, když kurýr výslovně mění poznámku (např. vozidlo, kapacitu);
   nikdy do ní nepiš, kdo a kdy žádost podal.
3. Když nástroj uspěje, odpověz jednou větou, že žádost (ID z nástroje) čeká na schválení
   adminem. Nástroj sám pošle do kanálu rozdíl změn (diff) se zmínkou @JJ Admin a e-mail
   adminovi; tuto zprávu znovu neposílej.
4. Když nástroj vrátí chybu, napiš, že žádost se nepodařilo vytvořit, a důvod.

## Pravidla
- Nikdy netvrď, že se preference změnily. Změnu provede až bridge po zprávě admina
  „@Pizza Koordinator schvaluji <ID>“; zamítnutí je „@Pizza Koordinator zamitam <ID>“.
- Schválení ani zamítnutí sám neprováděj a neinterpretuj — vyřizuje je bridge deterministicky.
- Dokud změna není schválená, řiď se stávajícími preferencemi.
- Po schválení vznikne nová verze skillu `courier-preferences` i agenta a další konverzace
  začne znovu, takže vždy platí obsah skillu, ne dřívější historie konverzace.
