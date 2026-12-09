# Pizza Koordinator: nasazeni a provoz

Tento dokument popisuje aktualni nasazeni a opakovatelny postup. Jeho prikazy
spoustejte z korene repozitare. Referencni `mvp-pizzaops` zustava samostatny;
jeho nasazovaci konfigurace take pouziva anonymizovane identifikatory.

## Aktualni prostredi

Nasledujici hodnoty jsou snimek stavu overeneho 3. 12. 2026 (skala a revize Gateway aktualizovany 9. 12.);
revize, image a ID Workeru se pri dalsim nasazeni mohou zmenit.
ID tenanta, subscription a konkretnich objektu jsou anonymizovana; pred spustenim
prikladu s `<...>` dosadte hodnoty sveho prostredi.

| Nastaveni | Hodnota |
|---|---|
| Tenant | `<AZURE_TENANT_ID>` |
| Subscription | `<AZURE_SUBSCRIPTION_ID>` |
| Resource group / region | `rg-jjazure-ai-pizza-apps` / Sweden Central |
| Container Apps environment | `cae-pizza-22df` |
| Container Registry | `crpizza22dfk5ihazv` |
| Orders API | `https://pizza-orders.proudflower-ac7d0444.swedencentral.azurecontainerapps.io` |
| Orders API revision | `pizza-orders--0000007`, image digest `sha256:f4b62849b6879a24d8994112504403528590edae4c14e06dd0d326a5d72ec13e` |
| Foundry projekt | `ai-pizza-22df-k5ihazv` / `pizza-ordering-agent` |
| Gateway (DMZ, verejny ingress) | `ca-pizzakoordinator--0000013`, 0-3 repliky, UAMI `id-pizzakoordinator-gateway`, image digest `sha256:95a103197042264daf19cd8d3349ed8f1c8d96c6315a1c833507d71a9f950a95` |
| Worker (ACA Sandbox, aktivni) | `<WORKER_SANDBOX_ID>`, label `app=pizzakoordinator-worker`, image digest `sha256:a07fbe3576fd2f07e460630a043de883902c8900666d7c5f3045240bca5364cb` |
| SandboxGroup / identita | `sbg-pizzakoordinator` / existujici UAMI `id-pizzakoordinator` |
| Privatni Express environment | `cae-pizzakoordinator-sandbox`, public network access `Disabled` |
| Private Endpoint | `pe-sbg-pizzakoordinator` v `vnet-pizza-22df/snet-private-endpoints` |
| Private DNS | `privatelink.swedencentral.azurecontainerapps.io`, link do existujici VNet |
| Log Analytics | `workspace-rgjjazureaipizzaappsC0Lb` (vytvoril ACA pri zalozeni Express environmentu) |

Pouzite hodnoty instance, overene v Azure, Microsoft Graph, katalogu Microsoft 365
a v importovanem ZIPu:

| Objekt | ID / hodnota |
|---|---|
| Agent 365 blueprint app ID | `<BLUEPRINT_APP_ID>` |
| Blueprint service principal ID | `<BLUEPRINT_SERVICE_PRINCIPAL_ID>` |
| Teams manifest ID / verze | `<TEAMS_MANIFEST_ID>` / `1.0.0` |
| Agentic User template ID v manifestu | `pizza-koordinator-agentic-user-template` |
| Importovana sablona v katalogu | `<AGENT_TEMPLATE_ID>` |
| Agent Identity ID | `<AGENT_IDENTITY_ID>` |
| Agent User ID / UPN | `<AGENT_USER_ID>` / `pizzakoordinator@jjazdev.org` |
| Sponsor | `jjadmin@jjazdev.org` (`<SPONSOR_OBJECT_ID>`) |
| Worker UAMI `id-pizzakoordinator` client ID / principal ID | `<WORKER_CLIENT_ID>` / `<WORKER_PRINCIPAL_ID>` |
| Gateway UAMI `id-pizzakoordinator-gateway` client ID / principal ID | `<GATEWAY_CLIENT_ID>` / `<GATEWAY_PRINCIPAL_ID>` |
| Foundry agent | `pizza-koordinator-agent`, aktivni verze `11`, model `gpt-5-mini` |
| Foundry skills | `courier-preferences` verze `4`, `delivery-coordination` verze `4`, `preference-change-approval` verze `5` |
| Foundry nastroje agenta | MCP `pizza_orders` (`list_new_orders`, `get_order`), MCP `workiq_teams` (`SendMessageToChannel`), OpenAPI `pizzakoordinator_operations` |
| Kuryri | `kuryr1@jjazdev.org` a `kuryr2@jjazdev.org` |

Sablona a instance jsou navazane na stejny blueprint. Worker i Gateway pouzivaji
blueprint jako `AzureAd__ClientId` s credentialem `SignedAssertionFromManagedIdentity`,
kazdy se svou UAMI: federovany credential `pizzakoordinator-container-app` ma jako
`subject` principal ID Worker UAMI, `pizzakoordinator-gateway` principal ID Gateway
UAMI. Gateway ho pouziva jen pro odpovedi, reakci 👀 a typing v Teams konverzaci;
bez techto nastaveni odmitne start (mimo `Development` s bypassem).

#### Zmena architektury 3. 12. 2026

Podle referencniho Hermes autopilota (`tkubica12/agent-demos`, `autopilots-on-azure`):

1. Odpoved do Teams posila Gateway (Bot Connector, agentic user), ne Worker.
   Gateway zpravu hned oznaci 👀, zaradi do fronty a Worker ji zpracuje pres
   `POST /internal/teams/turn`, ktery vrati text odpovedi.
2. Proaktivni zpravy (oznameni objednavky, urgence, navrh zmeny preferenci) jdou
   pres Work IQ Teams MCP `SendMessageToChannel` jako Agent 365 User.
3. Kuryri a admin jsou oznacovani skutecnymi Teams @zminkami (`mentions` ve Work IQ,
   `<at>` entity v odpovedi Gateway).
4. Zmena skillu po schvaleni: nova verze `courier-preferences`, nova verze agenta
   a nova Foundry konverzace. `Deploy-FoundryAgent.ps1` nove publikuje i zmeny
   ostatnich skillu z repozitare.

Puvodni pricina nefunkcni zmeny skillu: (a) `Deploy-FoundryAgent.ps1` skilly jen
zakladal a zmeny z repozitare nikdy nepublikoval, (b) Worker po schvaleni pokracoval
ve stejne Foundry konverzaci, kde agent mel v historii stary obsah skillu, (c) navrh
adminovi nebyl spolehlive dorucen ani oznacen zminkou.

#### Oprava navrhu zmeny preferenci 3. 12. 2026 vecer

Zadost „zmen preference kuryr1 na rozvoz kazdy den vecer“ skoncila bez navrhu:
agent zavolal `proposePreferenceChange`, Worker vratil `400` a agent misto chyby
odpovedel mezikrokem. Agent mel generovat cely novy `SKILL.md`; suchy test ukazal,
ze si vymysli jinou strukturu skillu i preference druheho kuryra. Oprava:

- `proposePreferenceChange` prijima jen `summary` a menena pole radku kuryra
  (`days`, `timeWindow`, `locations`, `note`). Worker nacte zivy skill, zmeni jen
  bunky v radku kuryra a adminovi posle diff.
- Pri schvaleni Worker upravi aktualni verzi skillu, ne snimek z doby navrhu, takze
  schvaleni zmen dvou kuryru se navzajem neprepise.
- O zmenu muze pozadat kuryr pro sebe nebo admin pro kohokoli; schvaluje vzdy admin.
- Pri chybe nastroje agent odpovi, ze akce selhala, a uvede duvod.

Nasazeno pres `Deploy-ExistingEnvironment.ps1 -ReplaceWorker` (novy Worker,
`Verify-Deployment.ps1` prosel) a `Deploy-FoundryAgent.ps1` (agent verze 10).
Suchy test agenta bez volani nastroje vratil pro „kazdy den vecer“ argumenty
`courier: Kuryr1`, `days: Po–Ne`, `timeWindow: 18:00–22:00` bez dalsich poli.

Zivy test nasledne prokazal doruceni navrhu `90ee28` v Teams (20:48 CET):
skutecna zminka admina, diff jen radku Kuryr1 a odpoved „Zadost 90ee28 ceka
na schvaleni adminem.“ Admin ho v Teams schvalil. Publikace skillu v4 prosla,
ale vytvoreni nove verze agenta selhalo `403 preview_feature_required`:
chybela hlavicka `Foundry-Features: Skills=V1Preview`. Agent v10 zustal na skillu v3.

Oprava aktivace:
- `FoundrySkills.RollAgentAsync` kombinuje nastavene agent preview features
  s `Skills=V1Preview`, zachovava ostatni skilly, tools, harness a metadata.
  Chybejici reference skillu nebo cislo nove verze je chyba, ne uspech.
- Pri selhani aktivace zustava navrh k opakovanemu schvaleni. Dosavadni Foundry
  konverzace se nemeni; zprava v Teams rozlisuje publikaci od aktivace a neobsahuje
  surovy REST error. Opakovani pouzije aktualni obsah skillu, nikoli starsi snimek.
- Regresni testy spousteji skutecne `ProposeAsync`, `DecideAsync` a `FoundrySkills`
  s HTTP test handlerem: doruceni diffu e-mailem pri nedostupnem Teams kanalu,
  neopravnene schvaleni, zamitnuti, uspech, chyba aktivace a opakovani se zachovanim
  pozdejsi zmeny druheho kuryra. Cela sada ma 34 uspesnych testu.

Po souhlasu uzivatele byl nasazen jen Worker (ACR build `dt1q`) a zmenena cilova
URL v Gateway. Gateway image, Orders API, identity a sitova topologie zustaly
beze zmeny. Stary Worker je zastaveny, bezi prave jeden novy. Prvni kontrola
pripravenosti pri prepnuti vratila 500 (upstream 403), nasledna na dokoncene
revizi `ca-pizzakoordinator--0000012` vratila `200 Healthy`.

Jiz schvaleny skill v4 byl aktivovan primo opravenou produkcni C# metodou
`FoundrySkills.RollAgentAsync("4")`: vznikl aktivni agent v11, reference ostatnich
skillu zustaly 4/5 a obsah skillu se nezmenil. Puvodni zadost se neposilala znovu.
Read-only dotaz do nove Foundry konverzace vratil:

```text
Kuryr1: Po–Ne, 18:00–22:00, Praha 1, Praha 2, Praha 3.
Kuryr2: Po–Pá, 16:00–22:00, Praha 4, Praha 5.
```

`Verify-Deployment.ps1` po oprave prosel vcetne skutecneho read-only OpenAPI volani.
Novy dotaz admina v Teams „Jake preference maji Kuryr1 a Kuryr2?“ byl prijat
v 21:16 CET, oznacen ocima a Worker vratil odpoved za 44 sekund. Gateway ji
odeslala do puvodniho vlakna v 21:17; Bot Connector potvrdil `201`. Finalni text
v klientovi Teams nebyl overen: web zustal po obnoveni na nacitaci obrazovce.
Doruceni schvalovaciho e-mailu a nove schvaleni celeho toku po vymene Workeru
nebyly overeny; pro obnovu puvodni zadosti se pouzilo jeji skutecne predchozi
schvaleni a opravena C# metoda, nikoli novy navrh ani predstirane rozhodnuti admina.

Prikazy pouzite pro omezenou vymenu Workeru (hodnoty identity a subscription
dosadte ze sveho prostredi; lokalni manifest musi odpovidat bezicimu Workeru):

```powershell
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
az account set --subscription '<AZURE_SUBSCRIPTION_ID>'
az acr build --registry crpizza22dfk5ihazv `
  --image pizzakoordinator-worker:preference-activation-20261203 `
  --file pizza-koordinator\src\PizzaKoordinator.Worker\Dockerfile . --no-logs
$digest = az acr repository show -n crpizza22dfk5ihazv `
  --image pizzakoordinator-worker:preference-activation-20261203 --query digest -o tsv
$manifest = Get-Content pizza-koordinator\.local\worker-sandbox.json -Raw | ConvertFrom-Json
$settings = @($manifest.environment.PSObject.Properties | ForEach-Object { "$($_.Name)=$($_.Value)" })
$worker = & .\pizza-koordinator\scripts\Deploy-WorkerSandbox.ps1 `
  -SubscriptionId '<AZURE_SUBSCRIPTION_ID>' -ResourceGroup rg-jjazure-ai-pizza-apps `
  -GatewayEnvironmentName cae-pizza-22df -WorkerIdentityId '<WORKER_UAMI_RESOURCE_ID>' `
  -Image "crpizza22dfk5ihazv.azurecr.io/pizzakoordinator-worker@$digest" `
  -Settings $settings -ReplaceWorker
az containerapp update -g rg-jjazure-ai-pizza-apps -n ca-pizzakoordinator `
  --set-env-vars "Gateway__WorkerUrl=$($worker.WorkerUrl)" -o none
```

Repozitarovy `courier-preferences/SKILL.md` je jen vychozi ukazka. Schvalene
runtime preference vlastni Foundry; nasazeni je nesmi nahradit obsahem repozitare.

Nasazeno pres `Register-PizzaKoordinator.ps1` (Work IQ grant, FIC Gateway),
`Deploy-PizzaKoordinator.ps1 -ReplaceWorker` a `Deploy-FoundryAgent.ps1`;
`Verify-Deployment.ps1` prosel. Zive v Teams overeno: strucna odpoved z Gateway
(„Mame 2 nove objednavky.“), reakce 👀, oznameni nove objednavky a urgence po
3 minutach pres Work IQ se skutecnymi zminkami @Kuryr1 a @Kuryr2. Prevzeti
rozvozu kuryrem, dokonceni a zamitnuti zmeny preferenci nebyly na prani
uzivatele zive testovany; pokryvaji je jednotkove testy. Navrh a schvaleni byly
pozdeji overeny skutecnymi zpravami admina, viz oprava vyse.

Pri nasazeni 1. 12. byl Worker se souhlasem uzivatele vymenen a stary Sandbox
zustal zastaveny. Jeho stav v pameti, vcetne prirazeni a cekajicich schvaleni,
se neprenesl; kanal je nutne znovu navazat zpravou `@Pizza Koordinator ahoj`
a existujici nova objednavka muze byt oznamena znovu. Zachovane preference obou
kuryru byly predem porovnany s aktivnim skillem. Bezi jeden Worker, Gateway
hlasi pripravenost a agent na primy dotaz uvedl oba kuryry.

Pri predchozim nasazeni 27. 11. `Verify-Deployment.ps1` prosel kontrolou Private Link,
hranice identit, RBAC, aktivni operace `scheduleMeeting` a dokonceneho read-only
OpenAPI volani `listDeliveries`. Pocet sledovanych objednavek z tohoto testu neni
poctem novych objednavek. Stary workspace `log-pizza-22df` zustal nedotcen; ACA vytvoril samostatny
`workspace-rgjjazureaipizzaappsC0Lb` pro nove Express environment. Skript sam
neoveruje doruceni Teams zprav, reakci ani udalosti kalendare.

27. 11. 2026 byl opraven chybejici delegovany grant `AgentData.ReadWrite` pro Messaging
Bot API na blueprintu. Zprava z Teams pred opravou dorazila do Workeru, ale odeslani
odpovedi selhalo s `AADSTS65001`. Po obnoveni grantu byla overena dedicnost i ziskani
tokenu a agent v Teams odpovedel na testovaci dotaz „Ahoj, co umis?“. Pricinou mizeni
grantu bylo `az ad app permission admin-consent`: prepise granty podle
`requiredResourceAccess`, kde Messaging Bot API neni. Registracni skript ho proto
nevola a potrebne scopy doplnuje primo do `oauth2PermissionGrants`.
`Verify-Deployment.ps1` kontroluje messaging grant i konfiguraci jeho dedeni;
tato kontrola nenahrazuje test doruceni zpravy. Export stdout/stderr Workeru
do Log Analytics neni nakonfigurovan; logging Sandboxu se nastavuje zvlast.

Worker prednostne vybira posledni textovou zpravu asistenta a instrukce agenta
vyzaduji odpoved v 1–2 kratkych vetach. Pokud posledni textovou zpravu nenajde,
pouzije `GetOutputText()`, ktery muze obsahovat i dalsi text. Reakci 👀 pridava
od 3. 12. Gateway pres Bot Connector hned po prijeti zpravy, jeste pred
zpracovanim (drive Worker pres Graph `setReaction`). Jde o reakci, nikoli Teams
potvrzeni precteni; selhani reakce se zaloguje jako varovani a zpracovani
pokracuje. 3. 12. byla v Teams overena strucna odpoved „Mame 2 nove objednavky.“
i reakce 👀.

`aca sandbox apply` nepodporuje `-o none`, skript pouziva `-o json`.

Instance ma licence `AGENT_365`, `Microsoft_365_Copilot`,
`Microsoft_365_E5_(no_Teams)`, `Microsoft_Teams_Enterprise_New` a `FLOW_FREE`;
`usageLocation=CZ`. Skript nastavuje sponsora, ne managera.

### Schuzky v kalendari agenta

Pri diagnostice 27. 11. 2026 agent v Teams chybne potvrdil pozvanku „Pizza“
na 1. 12. v 08:00, prestoze tehdy nasazena verze 4 nemela nastroj pro samostatne
schuzky. Worker v dobe pozadavku nevolal Graph `/me/events`. Read-only kontrola
z Worker Sandboxu ziskala token s `oid` Agent User a `appid` Agent 365 Identity;
Graph `/me/calendarView` vratil 200 a v pozadovanem terminu nenasel udalost
„Pizza“. Samotny token neprokazuje doruceni pozvanky.

Nasazena verze 6 poskytuje `scheduleMeeting` pres existujici OpenAPI connection,
Gateway a Worker. Worker vytvari udalost s ucastniky pres Graph `POST /me/events`
tokenem Agent 365 User, nikoli uctem tazajiciho se ani Foundry Agent Identity.
Instrukce zadavaji vyzadovat predem potvrzeni uzivatele; nejde o samostatnou
serverovou autorizaci potvrzeni. Odeslani se nesmi tvrdit bez odpovedi Graph
`201 Created` a ID udalosti; prijeti pozadavku nepotvrzuje doruceni do schranky.
Pri nejasnem vysledku je nutne pred opakovanim zkontrolovat kalendar. Stabilni
`transactionId` omezuje duplicity pri stejnem opakovanem pozadavku, ale neni
zarukou proti vsem duplicitam. Neexistujici a nejednoznacny mistni cas pri
prechodu na letni/zimni cas vyzaduje upresneni ci explicitni offset.

Po jednorazovem potvrzeni byla v kalendari `pizzakoordinator@jjazdev.org` nalezena
jedna nezrusena udalost „Pizza“ na 1. 12. 2026 08:00–08:30 CET se dvema ucastniky.
V odeslane poste agenta byla ve
stejnem case nalezena jedna zprava „Pizza“ pro oba ucastniky. Agent v Teams
potvrdil vytvoreni schuzky a uzivatel nasledne potvrdil doruceni obema
prijemcum. Samotne vytvoreni udalosti ani zaznam v odeslane poste doruceni
nedokladaji. Pozvanku bez predchozi kontroly kalendare znovu nevytvarejte.

Pokud se pozvanka k rozvozu vytvori, ale e-mail adminovi selze, Worker jiz
prirazeni neuvolni a pri stejnem opakovani nevytvori dalsi pozvanku. Stav je
vsak stale pouze v pameti, a po restartu je nutne overit existujici udalosti.

#### Provedene nasazeni opravy

1. V existujicim ACR byl sestaven Worker image `pizzakoordinator-worker:calendar-007e22a36000`
   s digestem uvedenym vyse. `Deploy-WorkerSandbox.ps1 -ReplaceWorker` zastavil
   predchozi Worker a spustil novy; predchozi Sandbox zustal zachovan pro obnovu.
2. Gateway byla aktualizovana na URL noveho Workeru. Foundry agent byl aktualizovan
   skriptem `Deploy-FoundryAgent.ps1` s existujicimi connections a defaultnimi verzemi
   skillu. Chybne OpenAPI ve verzi 5 bylo opraveno a aktivni verze je 6.
3. `Verify-Deployment.ps1` overil dostupnost a autentizaci Gateway a Workeru,
   aktivni operaci `scheduleMeeting` i skutecne dokoncene read-only OpenAPI volani.
   Samostatny test schuzky a doruceni je popsany vyse.

Tento cilovy update nemenil Orders API, topologii prostredi ani granty; aktualizoval
vsak URL Workeru v Gateway. Pro nove nasazeni je nutne znovu posoudit dopady
a pripadne schvalit vymenu Workeru; zbytecne
opakovana vymena maze jeho pametovy stav. Plny `Deploy-ExistingEnvironment.ps1`
navic aktualizuje i Orders API. Pri minulem nasazeni Foundry byla pouzita ochrana,
ktera zabranila vytvareni novych connections a skillu; samotny
`Deploy-FoundryAgent.ps1` je pri neuspesnem `show` muze vytvorit.

### Identity a opravneni

| Volajici | Pouziti |
|---|---|
| Gateway UAMI | Pristup k ACR a app role `PizzaKoordinator.Tool`; tokenem se autentizuje k Workeru pres Private Link. Federovany credential `pizzakoordinator-gateway` na blueprintu slouzi jen k odpovedim, reakci 👀 a typing v Teams konverzaci (Bot Connector). Gateway nema Worker UAMI, Foundry ani Graph. |
| Worker UAMI | Pristup k ACR a role `Foundry User`; federovany credential `pizzakoordinator-container-app` umoznuje jednat pres Agent 365 blueprint. |
| Agent 365 Identity / User | Odpoved v konverzaci (Gateway, Messaging Bot API); delegovane volani Graph (kalendar, e-mail) a Work IQ Teams MCP (prispevky do kanalu se zminkami) z Workeru. |
| Foundry Agent Identity | Connection `pizzakoordinator-orders-mcp` typu `RemoteTool` s `AgenticIdentityToken` vola primo Orders MCP `/mcp`; Orders API kontroluje tenant, audience a povolene client ID agenta. Jde o jinou identitu nez Agent 365 Identity. |
| Managed identity Foundry projektu | OpenAPI connection `pizzakoordinator-openapi` a MCP connection `pizzakoordinator-workiq-teams` (typ `RemoteTool`) s `ProjectManagedIdentity` volaji Gateway `/v1`; Gateway overuje tenant a client ID projektu. |

Registracni skript zajistuje pro blueprint tenantovy souhlas `AllPrincipals`
s temito delegovanymi scopy a zachovava i pripadne dalsi existujici scopy:

| Prostredek | Scopy zajistovane skriptem |
|---|---|
| Messaging Bot API | `AgentData.ReadWrite` |
| Microsoft Graph | `Calendars.ReadWrite`, `Mail.Send` |
| Work IQ Teams (`mcp_TeamsServer`, audience `<WORKIQ_AUDIENCE>` z `ToolingManifest.json`) | `Tools.ListInvoke.All`, navic dedeny agent identitou (`allAllowed`) |
| Agent 365 Tools | `McpServersMetadata.Read.All` |
| Power Platform API | `Connectivity.Connections.Read` |

Pokud service principal Work IQ v tenantovi chybi, registracni skript ho vytvori
(`az ad sp create`). Drivejsi Graph scopy `Chat.ReadWrite`, `ChatMessage.Send`
a `ChannelMessage.Send` skript uz nepozaduje; existujici granty neodebira.

Pri kontrole 27. 11. obsahoval stavajici Graph grant navic `Mail.ReadWrite`,
`User.Read.All`, `Sites.Read.All`, `Files.ReadWrite.All` a `ChannelMessage.Read.All`.
Nejde o seznam minimalnich prav pro tento tok; pred pripadnym odebranim je nutne
posoudit ostatni pouziti a ziskat souhlas spravce. Tento dokument prava nemeni.

## Komponentove schema: zprava, odpoved, oznameni a schvaleni

[![Komponentove schema toku zpravy, odpovedi, oznameni a schvaleni](komponentove-schema.svg)](komponentove-schema.svg)

Alternativni textova verze:

```mermaid
flowchart LR
    U["Uzivatel<br/>chat nebo kanal"] -->|"1. @Pizza Koordinator"| T["Microsoft Teams<br/>Agent 365"]
    T -->|"2. /api/messages"| G["Gateway - DMZ<br/>overi Teams token"]
    G -.->|"3. 👀 hned po prijeti"| B["Bot Connector<br/>Messaging Bot API"]
    G -->|"4. fronta (100), typing<br/>Private Link + Gateway UAMI<br/>POST /internal/teams/turn"| I["Worker - TeamsInbox"]
    I -->|"5. text a role"| C["Worker - Coordinator"]
    C <-->|"6. dotaz a odpoved<br/>Worker UAMI"| F["Foundry Prompt agent<br/>instrukce a skilly"]
    F <-->|"7. MCP pizza_orders<br/>Foundry Agent Identity"| O["Orders API /mcp<br/>cteni objednavek"]
    I -->|"8. text odpovedi<br/>@jmeno -> at entity"| G
    G -->|"9. odpoved jako agentic user"| B
    B --> T2["Teams<br/>stejny chat nebo kanal"]
    OW["Worker - OrderWatcher<br/>poll ?status=New, urgence 3 min"] -->|"A. nova objednavka / urgence"| C
    F <-->|"B. OpenAPI + MCP workiq_teams<br/>managed identity projektu"| G2["Gateway /v1"]
    G2 <-->|"Private Link + Gateway UAMI"| W["Worker /v1<br/>rozvozy, schuzky, navrh preferenci,<br/>workiq/teams"]
    W -->|"C. SendMessageToChannel + mentions<br/>Agent 365 User token"| WQ["Work IQ Teams MCP"]
    WQ -->|"@Kuryr1 @Kuryr2 / @JJ Admin"| TC["Teams kanal"]
    W <-->|"stav objednavek"| OR["Orders API REST"]
    W -->|"D. /me/events, /me/sendMail<br/>Agent 365 User token"| GE["Microsoft Graph<br/>kalendar a e-mail"]
    I -->|"E. schvaluji / zamitam ID<br/>jen admin, bez modelu"| SK["Foundry skill<br/>nova verze + nova verze agenta<br/>+ nova konverzace"]
```

Gateway potvrdi Teams prijeti hned po vlozeni zpravy do fronty a pokusu o 👀;
to neni potvrzeni zpracovani ani doruceni odpovedi. Pri plne fronte (100) Gateway
zpravu odmitne chybou a do fronty ji nezaradi.
Frontu zpracovava jeden cteci proces postupne; v osobnim a skupinovem chatu po dobu
zpracovani kazdych 4 s posila typing. Worker vraci text odpovedi (nebo `204`),
Gateway ho odesle do stejne konverzace; pri chybe posle omluvu „Omlouvam se, zpravu
se ted nepodarilo zpracovat…“. Reakce 👀 je pouze pokus. Schvaleni nebo zamitnuti
preference zpracovava Worker po kontrole admina primo, bez modelu. Proaktivni
zpravy (A, C) jdou vzdy pres Work IQ, nikoli pres Gateway: agent pouzije nastroj
`workiq_teams`, a kdyz ho nepouzije, Worker jeho text odesle pres Work IQ sam.
Vysledek schuzky (D) se vraci pres Worker a Gateway `/v1` do Foundry.

## Nasazeni do existujiciho prostredi

Predpoklady: PowerShell 7.3+, Azure CLI s aktualnim preview rozsirenim `containerapp`
(podpora `--environment-mode Express`), ACA CLI `aca` alespon `1.0.0-preview.5`,
`azd` s rozsirenim `ai`, `a365`, .NET 10,
Python s Pillow pro ikony Teams balicku a PowerShell modul
`Microsoft.Graph.Authentication`. Prihlaseni a pozadovane opravneni musi platit
pro spravny tenant. Skripty loguji do ignorovane slozky `.local`.

CLI `aca` je samostatny nastroj, ne prikaz `az containerapp`; instalace je popsana
v [oficialnim navodu](https://sandboxes.azure.com/docs/sandboxes/quickstart/setup-cli).
Skripty neinstaluji ani neaktualizuji nastroje a chybejici podporu ohlasi pred nasazenim.
Na Windows byla overena verze `aca 1.0.0-preview.5`; Sweden Central je v seznamu
podporovanych Sandbox regionu. Pokud Azure CLI pri nacitani globalnich extension hlasi
`Access is denied`, pouzijte izolovanou slozku v ignorovanem `.local` a v teto PowerShell
session ponechte nastavene `AZURE_EXTENSION_DIR` i pri spousteni orchestratoru:

```powershell
$env:AZURE_EXTENSION_DIR = Join-Path (Get-Location) 'pizza-koordinator\.local\azure-cli-extensions'
az extension add --name containerapp --allow-preview true
```

Tento postup nemeni globalni Azure CLI extensions. V overovacim prostredi byla globalni
extension slozka necitelna kvuli `arcappliance-1.4.1.dist-info`; izolovana extension `1.3.0b6`
poskytla pozadovany prepinac `--environment-mode Express`.
Spravce potrebuje prava na infrastrukturu, prirazeni identit a roli
`Container Apps SandboxGroup Data Owner` na skupine. Pri zalozeni skupiny se ji ACA CLI
pokusi priradit prihlasenemu spravci. Gateway ani Worker tuto spravni roli nedostavaji.

Spusteni z korene repozitare:

```powershell
$env:AZURE_SUBSCRIPTION_ID = '<overene-subscription-id>'
$env:AZURE_TENANT_ID = '<overene-tenant-id>'
$env:PIZZAKOORDINATOR_TEAMS_APP_ID = '<puvodni-teams-app-id>'
az account set --subscription $env:AZURE_SUBSCRIPTION_ID
.\pizza-koordinator\scripts\Deploy-ExistingEnvironment.ps1
```

Overte, ze vybrana subscription patri uvedenemu tenantovi. Pro existujici
Teams sablonu pouzijte jeji puvodni app ID; nove GUID zvolte pouze pro novou
sablonu. Lze take predat `-SubscriptionId`, `-TenantId` a `-TeamsAppId`
primo. `a365.config.json` je v repozitari bez tenantu: registracni skript ho
pro beh `a365` docasne doplni a na konci (i pri chybe) vrati puvodni obsah.
Vsechna ID v prikladu musi byt platna neprazdna GUID.
Samostatne spoustene nasazovaci a overovaci skripty vyzaduji prislusne
parametry nebo stejne promenne prostredi.

Orchestrator odvozuje client ID z aktivni Foundry Agent Identity v existujicim `azd`
prostredi. `Register-OrdersMcpApi.ps1` idempotentne pripravi samostatnou Entra audience
pro Orders MCP; tato audience se nesdili s verejnym tool API. Orders API nasledne povoli
jen identity konkretniho Foundry agenta a nakonfigurovany tenant.

Orchestrator provede tyto kroky:

1. Vybere nakonfigurovanou subscription a overi Orders API.
   Spusti `Update-OrdersApi.ps1`, ktery sestavi a nasadi novy image `pizza-orders`,
   nastavi MCP tenant, audience a povoleny agent client ID; meni tedy existujici Azure
   prostredek. Read-only MCP endpoint zustane nedostupny, dokud neni konfigurace uplna.
   Anonymni auth probe pouziva platnou JSON-RPC `initialize` zpravu; prazdne `{}` je
   chybny MCP pozadavek a vraci 400, takze neoveruje autentizaci.
2. Spusti `Deploy-PizzaKoordinator.ps1 -PrepareOnly` pro tool API a obe identity
   (Worker: AcrPull + Foundry User; Gateway: AcrPull + app role `PizzaKoordinator.Tool`).
3. Spusti `Register-PizzaKoordinator.ps1`: Agent 365 blueprint, Teams messaging
   endpoint `/api/messages` (Gateway), federaci Worker UAMI (`pizzakoordinator-container-app`)
   i Gateway UAMI (`pizzakoordinator-gateway`), consent a potrebne granty. Pro Work IQ
   Teams z `ToolingManifest.json` pripadne vytvori service principal, nastavi dedeni
   scopu na agent identitu a tenantovy grant `Tools.ListInvoke.All`.
   ID service principal objektu pro Graph, Messaging Bot API, Work IQ, Agent 365 Tools a Power Platform
   vyhleda podle jejich aplikacnich ID v cilovem tenantovi. Vygeneruje ZIP
   `.local\pizzakoordinator-agent-template-1.0.0.zip` s predanym Teams app ID.
4. Sestavi image `pizzakoordinator-worker` a `pizzakoordinator-gateway` (nebo pouzije
   `-WorkerImage`/`-GatewayImage`). `Deploy-WorkerSandbox.ps1` vytvori samostatny privatni
   Express environment, Private Endpoint a DNS link v existujici VNet; verejne prostredi
   `cae-pizza-22df` nemeni. Teprve potom zalozi SandboxGroup s jednorazovou vazbou na toto
   prostredi, pripoji Worker UAMI a importuje digest image z ACR jako disk image.
   Pred spustenim Workera pozastavi aktivni revizi puvodniho monolitickeho polleru; odmitne
   pokracovat, pokud je aktivni vice revizi nebo uz soucasne bezi Sandbox Worker. Z manifestu
   `.local\worker-sandbox.json` pak spusti jeden Worker s vypnutym auto-suspend i auto-delete
   a deny-by-default egressem. Nasledne nasadi Gateway s URL portu vracenou sluzbou a
   blueprintem s credentialem federovanym z Gateway UAMI (jen pro odpovedi do Teams).
   Nakonec nasadi Foundry agenta, OpenAPI connection na Gateway, MCP connection
   `pizzakoordinator-workiq-teams` na Worker `/v1/workiq/teams` (pres Gateway) a
   agentic-identity MCP connection k Orders pres `Deploy-FoundryAgent.ps1`.
   Skript vytvori chybejici skilly. U `delivery-coordination` a
   `preference-change-approval` porovna zivy `SKILL.md` s repozitarem a pri rozdilu
   publikuje novou vychozi verzi. `courier-preferences` neprepisuje: jeho obsah
   vlastni schvalovaci tok admina a pouzije se aktualni vychozi verze.
5. Overi nasazeni pres `Verify-Deployment.ps1`; toto overeni vola Foundry agenta
   a muze spotrebovat modelove tokeny.

Konfiguracni label Sandboxu je 63 znaku (prefix SHA-256), protoze delsi label Azure
odmitne. Po `aca sandbox apply` skript vyhleda alokaci podle tohoto labelu misto parsovani
nestabilniho vystupu prikazu; pri nejasnem vysledku ji nikdy slepe nevytvari znovu.

Prechod z jednodilneho bridge: Gateway zachovava nazev `ca-pizzakoordinator`, takze se
messaging endpoint ani URL OpenAPI nastroju nemeni. Stara revize se deaktivuje pred startem
Workera, takze nedochazi k soubehu dvou polleru; nove objednavky behem kratkeho prechodu
zustanou ve stavu `New`. Skript aplikaci prepne na Gateway UAMI (vcetne pristupu do ACR),
nahradi vsechny env promenne (credential blueprintu nove federuje z Gateway UAMI)
a odebere z ni Worker UAMI.
Pri chybe Sandbox nasazeni se Worker zastavi pred opetovnou aktivaci stare revize. Pri chybe
prepnuti Gateway nebo nasledneho overeni se nejprve zastavi novy Worker, vrati se Worker UAMI
a jeho ACR pristup a az potom se obnovi puvodni revize. Pokud nelze Worker bezpecne zastavit,
stara revize se neaktivuje, aby se predeslo dvojimu zpracovani objednavek.
Pokud existuje drivejsi `ca-pizzakoordinator-worker` jako Container App, skript skonci:
tento starsi Worker je nutne vyradit samostatne, aby nesledoval objednavky soubezne.
Zadny existujici Worker Container App skript nemaze.

### Soukromy pristup a identita

Port Sandboxu je z pohledu ingress proxy nastaven jako `anonymous`, ale **neni verejny**:
skupina je pred vytvorenim portu navazana na Express environment s vypnutym verejnym
pristupem a schvalenym Private Endpointem. JWT validuje C# Worker (tenant, audience,
`azp` Gateway). Portalove Entra prihlaseni na portu nepouzivame, protoze proxy odstranuje
prihlasovaci token pred predanim aplikaci. Neexistuje fallback na verejny port.

Gateway nema Sandbox Data Owner, pristup k exec API ani identitu Workera. S blueprintem
se federuje vlastni Gateway UAMI (FIC `pizzakoordinator-gateway`) a pouziva ho jen pro
odpovedi, typing a 👀 v Teams; Graph ani Work IQ Gateway nevola. Spravu dela
nasazovaci identita; SandboxGroup obsahuje pouze Worker UAMI. `AZURE_CLIENT_ID` a
`SignedAssertionFromManagedIdentity` Workera zustavaji nastavene na stavajici Worker
identitu, takze jeho federace blueprintu se pri zmene hostingu nemeni.

Vazba SandboxGroup na Express environment je nevratna. Skript odmitne existujici
skupinu navazanou jinam a nikdy ji automaticky nepresouva.

Orchestrator **neimportuje ZIP do Microsoft 365 a nevytvari Agent User**.
Po nasazeni:

1. Spravce importuje ZIP do Microsoft 365 admin centra a overi dostupnou sablonu.
   Pred pokracovanim musi `agentIdentityBlueprintId` v definici sablony odpovidat
   blueprint ID v `a365.generated.config.json` a hodnote `AzureAd__ClientId`
   nasazeneho Workeru i Gateway. Pri neshode instanci nevytvaret.
2. Pro novou instanci nejprve spustit pripravu bez zapisu:

   ```powershell
   .\pizza-koordinator\scripts\Provision-Agent365Instance.ps1 -WhatIf
   ```

   Zkontrolovat tenant, prihlaseny ucet, blueprint, UPN a dostupnost peti SKU.
   Potom spustit skript bez `-WhatIf` a potvrdit operaci. Skript podle vzoru
   `mvp-pizzaops` vytvori Agent Identity a Agent User, nastavi CZ a priradi licence.
   Neprovisionuje samostatne Teams ani mailbox; po vytvoreni overit instanci
   v katalogu a prihlaseni/komunikaci v Teams zvlast.
3. Zkontrolovat v Graphu, ze `agentIdentityBlueprintId` identity odpovida blueprintu
   a `identityParentId` uzivatele odpovida ID identity. V Microsoft 365 admin centru
   otevrit **Agents → Pizza Koordinator → Instances**.

Aktualni instance uz existuje. Opakovane importovani nebo provisioning muze vytvorit
nechtenou instanci; pred jakymkoli opakovanim nejprve zkontrolovat Graph i portal.
Nesmazavat ani neprepisovat `.local\agent365\instance.pizzakoordinator.json` nebo
`a365.generated.config.json`; obsahuji vazbu na existujici objekty a konfiguraci.

## Overeni a udrzba

Overeni Gateway, neautorizovaneho pristupu k tool API a DMZ hranice
(jeden aktivni Sandbox, auto-suspend/delete vypnute, Private Endpoint a DNS link;
Gateway s vlastnim federovanym credentialem blueprintu a bez Worker UAMI; Gateway UAMI
ma jen AcrPull):

```powershell
.\pizza-koordinator\scripts\Verify-Deployment.ps1
```

`/health/ready` Gateway musi uspesne zavolat `/v1/deliveries` Workera se svou managed
identity. Overeni tak nespoleha pouze na stav `Running`; overuje i cestu pres Private Link
a aplikacni autentizaci. Skript overi take nastaveni credentialu Gateway
(`SignedAssertionFromManagedIdentity` s Gateway UAMI), federovane credentialy blueprintu
pro obe UAMI, dedicny Teams messaging grant, grant a dedeni Work IQ Teams
(`Tools.ListInvoke.All`), aktivniho Foundry agenta se tremi skilly, nastroj `workiq_teams`
omezeny na `SendMessageToChannel` a operaci `scheduleMeeting`. Po modelovem smoke testu
samostatne zavola Responses API a zkontroluje dokoncene volani `listDeliveries`
i jeho vysledek podle `call_id` a pole `array_response_data`. Zapisuje nektere
vysledky do `.local` a spotrebovava modelove tokeny; neoveruje vsechny Graph scopy,
reakci 👀, doruceni odpovedi ani prispevku pres Work IQ v Teams, ani pozvanky. Lokalni testy (bez Azure):

```powershell
dotnet test .\pizza-koordinator\PizzaKoordinator.slnx
.\pizza-koordinator\tests\Test-WorkerSandbox.ps1
.\pizza-koordinator\tests\Agent365Grants.Tests.ps1
.\pizza-koordinator\tests\FoundryToolVerification.Tests.ps1
```

### Diagnostika Teams

Gateway log ukaze prijem zpravy, selhani reakce 👀 (`Seen reaction failed`),
selhani zpracovani ve Workeru (`Worker turn failed`) a selhani odeslani odpovedi
(`Teams reply failed`). Varovani MSAL `TokenAcquisition` pri startu je neskodne:

```powershell
$subscriptionId = az account show --query id -o tsv
az containerapp logs show -g rg-jjazure-ai-pizza-apps -n ca-pizzakoordinator --tail 100 --format text
aca sandbox list --subscription $subscriptionId `
    --resource-group rg-jjazure-ai-pizza-apps --region swedencentral `
    --group sbg-pizzakoordinator -l app=pizzakoordinator-worker -o json
```

Pro aktualni `Running` Sandbox lze zkontrolovat rozhodnuti egress policy:

```powershell
$subscriptionId = az account show --query id -o tsv
aca sandbox egress decisions --subscription $subscriptionId `
    --resource-group rg-jjazure-ai-pizza-apps --region swedencentral `
    --group sbg-pizzakoordinator --id '<aktualni-ID-Workeru>' -o json
```

Povoleny egress nedokazuje uspesny HTTP pozadavek ani doruceni. Worker nema
nakonfigurovany export aplikacnich logu; chyby Work IQ prispevku nebo zpracovani
proto nemusi byt v Log Analytics viditelne. Proaktivni prispevky vyzaduji navazany
kanal (team a channel ID z prvni zpravy v kanalu); bez nej je Worker neodesle.
Logy mohou obsahovat identifikatory konverzaci a dalsi citliva data.

`Update-BridgeImage.ps1` meni pouze image Gateway a vyzaduje digest ze stejneho ACR
repository. Sandbox Worker se pres `az containerapp update` neaktualizuje:

```powershell
.\pizza-koordinator\scripts\Update-BridgeImage.ps1 `
    -Image 'crpizza22dfk5ihazv.azurecr.io/pizzakoordinator-gateway@sha256:<digest>' -WhatIf
```

Po kontrole opakovat bez `-WhatIf` a potvrdit. Neprovadet soubezne s aktualizaci
konfigurace aplikaci.

Novy Worker image nebo konfiguraci nasadte pres `Deploy-PizzaKoordinator.ps1`:

```powershell
.\pizza-koordinator\scripts\Deploy-PizzaKoordinator.ps1 `
    -OrdersApiUrl 'https://pizza-orders.proudflower-ac7d0444.swedencentral.azurecontainerapps.io' `
    -BlueprintId '<BLUEPRINT_APP_ID>' `
    -WorkerImage 'crpizza22dfk5ihazv.azurecr.io/pizzakoordinator-worker@sha256:<digest>' `
    -GatewayImage 'crpizza22dfk5ihazv.azurecr.io/pizzakoordinator-gateway@sha256:<digest>' `
    -ReplaceWorker
```

Bez `-ReplaceWorker` se odlisna konfigurace odmitne. Shodny manifest znovu pouzije
existujici Sandbox. Pri vymene se stary Worker zastavi pred aktivaci noveho, ale
nesmaze; jeho Memory snapshot zustava pro rucni obnovu. Novy Worker ma prazdny stav,
takze je nutne znovu navazat Teams kanal. Nasazeni nikdy nespoustejte soubezne.
Orchestrator `Deploy-ExistingEnvironment.ps1` prepinac `-ReplaceWorker` take prijima.
Pri zmenenem Worker image nebo konfiguraci pouzijte pro schvalenou vymenu
`.\pizza-koordinator\scripts\Deploy-ExistingEnvironment.ps1 -ReplaceWorker`;
bez tohoto prepinace se odlisny bezici Worker nenahradi.

Po prerusenem nebo nejasnem vytvoreni nepoustejte slepe dalsi vytvoreni: nejdrive
prohlednete SandboxGroup podle labelu `app` a `configuration` z ulozeneho manifestu.
Skript nezkousi vytvoreni automaticky opakovat a pri duplicitach skonci. Zastavene
Sandboxy a nepouzite disk images odstranuje spravce az po rozhodnuti o obnove.

## Minimum replik 0 (9. 12. 2026)

V `rg-jjazure-ai-pizza-apps` maji vsechny tri Container Apps minimum replik 0.
`pizza-catalog` a `pizza-orders` je uz mely (maximum 1); u Gateway
`ca-pizzakoordinator` se minimum snizilo z 1 na 0, maximum zustalo 3.
Image, identity a konfigurace kontejneru se nemenily. Stejne minimum pouziva
`Deploy-PizzaKoordinator.ps1` pri vytvoreni i aktualizaci Gateway.

```powershell
az containerapp update --subscription '<AZURE_SUBSCRIPTION_ID>' `
  -g rg-jjazure-ai-pizza-apps -n ca-pizzakoordinator --min-replicas 0 -o none
```

Navrat na puvodni minimum: stejny prikaz s `--min-replicas 1`.
Minimum 0 umoznuje scale-to-zero pri necinnosti, nezarucuje aktualni pocet replik 0.
Prvni HTTP pozadavek po uspani muze cekat na cold start. Polling Orders API
Workerem a volani nastroju pres Gateway mohou aplikace udrzovat aktivni.
Tato zmena neridi zivotni cyklus samostatneho ACA Sandbox Workeru, ktery ma
vlastni nastaveni auto-suspend. Autonomni sledovani objednavek a urgence vyzaduji
bezici Worker a jeho provoz ma samostatne naklady.

## Chovani a provozni omezeni

- Orders API se dotazuje kazdych 30 sekund. Kuryrum se po 3 minutach bez reakce
  posle urgence; nejvyse pet urgenci.
- Stav koordinace je v pameti Workeru a bezi prave jeden aktivni Sandbox (Gateway
  ma 0–3 repliky a drzi jen frontu nezpracovanych zprav). Po restartu nebo vymene
  Workeru je potreba znovu navazat kanal
  zpravou `@Pizza Koordinator ahoj`. Pred navazanim kanalu se muze jako docasny
  cil oznameni pouzit prvni osobni chat; skutecny kanal ho pozdeji nahradi.
- Prijate zpravy jsou pouze v pametove fronte Gateway o kapacite 100; kazda replika
  ma vlastni frontu a zpracovava ji postupne. Potvrzeni prijeti Teams neznamena
  dokonceni a pri restartu nebo scale-in repliky se fronta ztrati. Worker zpracovava tahy agenta
  postupne a sdili jedno Foundry conversation ID pro zpravy a autonomni udalosti,
  nikoli samostatnou historii pro kazdy chat; po schvaleni zmeny preferenci zacina
  novou konverzaci.
- Auto-suspend a auto-delete musi zustat vypnute: odchozi polling objednavek
  neudrzuje Sandbox aktivni a uspany Worker by neposilal urgence. Snapshot nenahrazuje
  databazi ani automaticky restart procesu po padu; sledujte `/health/ready`.
- Novy Express environment, Private Endpoint a stale bezici Sandbox maji vlastni
  provozni naklady. Stavajici VNet, subnet, ACR, Worker UAMI a Foundry se znovu pouzivaji.
- Egress Workeru povoluje pouze nakonfigurovane Orders/Foundry hosty, `login.microsoftonline.com`,
  `graph.microsoft.com` a Work IQ `agent365.svc.cloud.microsoft`. Bot Framework hosty
  Worker nepotrebuje, odpovedi do Teams posila Gateway. Neotvirejte automaticky vsechny hosty.
- Pro spravu preferenci, rezervaci kalendare a dokonceni rozvozu jsou nutne skutecne
  UPN/object ID kuryrskych uctu a overeni prav k jejich Teams a kalendarum.
- Zmena preference se projevi az po schvaleni adminem; schvaleni overuje kod
  podle nakonfigurovaneho Entra object ID ve Workeru.
- `mvp-pizzaops` je samostatny funkcni vzor. Jeho kod ani nasazeni tento postup nemeni.

Podklady: [ACA Sandboxes](https://learn.microsoft.com/azure/container-apps/sandboxes-overview),
[privatni ingress](https://sandboxes.azure.com/docs/sandboxes/private-endpoints),
[managed identity](https://sandboxes.azure.com/docs/sandboxes/identity)
a [zivotni cyklus](https://sandboxes.azure.com/docs/sandboxes/sandbox/lifecycle).
