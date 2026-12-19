using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

// Fyller en organisasjon med oppdiktede data til demo og salg: kunder, prosjekter med dører,
// tilbud i alle statuser, arbeidsordre fra ny til fakturert, timer, lager og bestillinger.
// Kjøres fra Plattform → organisasjonen. Alt merkes med «Demodata» så det kan slettes igjen.
//
// Sikkerhet:
// - Ingen e-post eller varsler sendes (db.UtenVarsler).
// - «Fakturert» er bare status i portalen. Ingenting sendes til Tripletex eller PowerOffice.
// - Alle e-postadresser slutter på .invalid, og demo-montørene har ikke passord.
public class DemodataService(ApplicationDbContext db)
{
    public const string Merke = "Demodata";
    private const string EpostDomene = "demo.invalid";

    public sealed record Resultat(int Kunder, int Prosjekter, int Tilbud, int Arbeidsordre, int Timer, int Bestillinger);

    private readonly Random _r = new(2026);
    private readonly DateTime _idag = DateTime.Today;

    public Task<bool> HarDemodataAsync() => db.Kunder.AnyAsync(k => k.Notater == Merke);

    public async Task<Resultat> FyllAsync()
    {
        if (await HarDemodataAsync())
        {
            throw new InvalidOperationException("Organisasjonen har allerede demodata. Slett dem først.");
        }

        db.UtenVarsler = true;
        var varer = await db.Components.Include(c => c.Type)
            .Where(c => c.Aktiv && c.PrisNetto > 0)
            .OrderBy(c => c.Id).Take(400).ToListAsync();
        varer = varer.OrderBy(_ => _r.Next()).ToList();

        var (admin, montorer) = await BrukereAsync();
        var kunder = await KunderAsync();
        var prosjekter = await ProsjekterAsync(kunder, admin, montorer, varer);
        var tilbud = await TilbudAsync(prosjekter, kunder, varer);
        var (ordre, timer) = await ArbeidsordreAsync(kunder, prosjekter, tilbud, admin, montorer, varer);
        var bestillinger = await LagerAsync(montorer, prosjekter, ordre, varer);

        return new Resultat(kunder.Count, prosjekter.Count, tilbud.Count, ordre.Count, timer, bestillinger);
    }

    // ---------- Brukere ----------

    private async Task<(Bruker? Admin, List<Bruker> Montorer)> BrukereAsync()
    {
        var aktive = await db.Brukere.Where(b => b.Aktiv && b.SlettetDato == null && !b.ErSkjult).ToListAsync();
        var admin = aktive.FirstOrDefault(b => b.Rolle == BrukerRolle.Admin) ?? aktive.FirstOrDefault(b => b.Rolle == BrukerRolle.Prosjektleder);
        var montorer = aktive.Where(b => b.Rolle == BrukerRolle.Montor).Take(4).ToList();
        if (montorer.Count >= 3)
        {
            return (admin, montorer);
        }

        // Demo-montører uten passord: de kan ikke logge inn, men vises på ordre og timer.
        foreach (var navn in new[] { "Anders Lie", "Jonas Berg", "Per Nilsen" }.Take(3 - montorer.Count))
        {
            var bruker = new Bruker
            {
                Navn = navn,
                Epost = $"{navn.ToLowerInvariant().Replace(' ', '.')}@{EpostDomene}",
                Rolle = BrukerRolle.Montor,
                Stilling = "Montør (demo)",
            };
            db.Brukere.Add(bruker);
            montorer.Add(bruker);
        }
        await db.SaveChangesAsync();
        return (admin, montorer);
    }

    // ---------- Kunder ----------

    private static readonly (string Navn, KundeType Type, string Kontakt, string Rolle, string Adresse, string Postnr, string Sted)[] KundeListe =
    [
        ("Fjordbyen Eiendom AS", KundeType.Eiendomsforvalter, "Kari Solberg", "Eiendomssjef", "Strandgata 14", "4370", "Egersund"),
        ("Dalane Næringsbygg AS", KundeType.Bedriftskunde, "Line Haugen", "Driftsleder", "Industriveien 7", "4370", "Egersund"),
        ("Sokndal kommune", KundeType.DetOffentlige, "Jonas Ramsland", "Byggdrift", "Gamleveien 2", "4380", "Hauge i Dalane"),
        ("Brl. Sjøkanten", KundeType.Borettslag, "Hilde Vatne", "Styreleder", "Sjøkanten 3", "4005", "Stavanger"),
        ("Sameiet Torgterrassen", KundeType.Sameie, "Ole Mydland", "Styreleder", "Torget 9", "4400", "Flekkefjord"),
        ("Byggmester Tjelta AS", KundeType.Entreprenor, "Henrik Tjelta", "Prosjektleder", "Verkstedveien 21", "4306", "Sandnes"),
        ("Jæren Bygg og Anlegg AS", KundeType.Entreprenor, "Mona Hetland", "Innkjøper", "Næringsparken 4", "4340", "Bryne"),
        ("Vest Entreprenør AS", KundeType.Entreprenor, "Rune Skjæveland", "Prosjektleder", "Forusbeen 30", "4033", "Stavanger"),
        ("Lyngdal Helsesenter", KundeType.DetOffentlige, "Anne Berit Lindeland", "Teknisk ansvarlig", "Helseveien 1", "4580", "Lyngdal"),
        ("Stavanger Kontorhotell AS", KundeType.Bedriftskunde, "Marte Aase", "Daglig leder", "Kongsgata 40", "4005", "Stavanger"),
        ("Egersund Marina AS", KundeType.Bedriftskunde, "Thomas Omdal", "Havnesjef", "Havneveien 5", "4370", "Egersund"),
        ("Kvinesdal Sparebank", KundeType.Bedriftskunde, "Silje Netland", "Sikkerhetsansvarlig", "Storgata 12", "4480", "Kvinesdal"),
        ("Sandnes Tannklinikk", KundeType.Bedriftskunde, "Erik Fjelde", "Klinikkleder", "Langgata 66", "4306", "Sandnes"),
        ("Kari Nordmann", KundeType.Privatperson, "Kari Nordmann", "", "Bakkeveien 8", "4370", "Egersund"),
        ("Ola Nordmann", KundeType.Privatperson, "Ola Nordmann", "", "Lyngveien 22", "4400", "Flekkefjord"),
        ("Bryne Treningssenter AS", KundeType.Bedriftskunde, "Camilla Tu", "Daglig leder", "Storgata 50", "4340", "Bryne"),
    ];

    private async Task<List<Kunde>> KunderAsync()
    {
        var liste = new List<Kunde>();
        var i = 0;
        foreach (var k in KundeListe)
        {
            i++;
            var epost = $"post{i}@{EpostDomene}";
            var kunde = new Kunde
            {
                Navn = k.Navn,
                Type = k.Type,
                OrgNr = k.Type == KundeType.Privatperson ? null : $"9{_r.Next(10000000, 99999999)}",
                Kontaktperson = k.Kontakt,
                Telefon = $"9{_r.Next(1000000, 9999999)}",
                Epost = epost,
                Adresse = k.Adresse,
                Postnr = k.Postnr,
                Sted = k.Sted,
                Notater = Merke,
                TripletexMaSendes = false,
                OpprettetDato = _idag.AddDays(-_r.Next(40, 400)).ToUniversalTime(),
            };
            if (k.Type != KundeType.Privatperson)
            {
                kunde.Kontaktpersoner.Add(new KundeKontaktperson
                {
                    Navn = k.Kontakt,
                    Rolle = k.Rolle,
                    Telefon = kunde.Telefon,
                    Epost = $"{k.Kontakt.Split(' ')[0].ToLowerInvariant()}{i}@{EpostDomene}",
                });
            }
            db.Kunder.Add(kunde);
            liste.Add(kunde);
        }
        await db.SaveChangesAsync();
        return liste;
    }

    // ---------- Prosjekter og dører ----------

    private sealed record ProsjektPlan(string Navn, int Kunde, ProsjektType Type, ProsjektStatus Status, int Dorer, string Adresse, string Postnr, string Sted);

    private static readonly ProsjektPlan[] ProsjektListe =
    [
        new("Kontorbygg Strandgata – nye låser og ADK", 0, ProsjektType.Rehabilitering, ProsjektStatus.UnderArbeid, 18, "Strandgata 14", "4370", "Egersund"),
        new("Næringsbygg Industriveien – nybygg", 1, ProsjektType.Nybygg, ProsjektStatus.Tilbud, 24, "Industriveien 9", "4370", "Egersund"),
        new("Hauge skole – rømningsdører", 2, ProsjektType.Rehabilitering, ProsjektStatus.UnderArbeid, 14, "Skoleveien 10", "4380", "Hauge i Dalane"),
        new("Brl. Sjøkanten – hovednøkkelsystem", 3, ProsjektType.Rehabilitering, ProsjektStatus.Overlevert, 12, "Sjøkanten 3", "4005", "Stavanger"),
        new("Torgterrassen – automatikk inngangsparti", 4, ProsjektType.Automatikk, ProsjektStatus.Aktiv, 4, "Torget 9", "4400", "Flekkefjord"),
        new("Boligblokk Gauselvågen – entreprise", 5, ProsjektType.Nybygg, ProsjektStatus.Tilbud, 20, "Gauselvågen 2", "4032", "Stavanger"),
        new("Lyngdal Helsesenter – adgangskontroll", 8, ProsjektType.Rehabilitering, ProsjektStatus.UnderArbeid, 16, "Helseveien 1", "4580", "Lyngdal"),
        new("Kontorhotell Kongsgata – ombygging 3. etg", 9, ProsjektType.Rehabilitering, ProsjektStatus.Avsluttet, 10, "Kongsgata 40", "4005", "Stavanger"),
        new("Kvinesdal Sparebank – sikring hvelv", 11, ProsjektType.Rehabilitering, ProsjektStatus.TilbudAvslatt, 6, "Storgata 12", "4480", "Kvinesdal"),
        new("Egersund Marina – servicebygg", 10, ProsjektType.Nybygg, ProsjektStatus.Aktiv, 8, "Havneveien 5", "4370", "Egersund"),
        new("Treningssenter Bryne – ny ADK", 15, ProsjektType.Automatikk, ProsjektStatus.Registrert, 6, "Storgata 50", "4340", "Bryne"),
    ];

    private static readonly string[] Rom = ["Trapperom", "Korridor", "Kontor", "Møterom", "Lager", "Teknisk rom", "Garderobe", "Hovedinngang", "Bod", "Personalrom", "Resepsjon", "Sluse"];
    private static readonly string[] Brann = ["", "", "EI 30", "EI 30-Sa", "EI 60", ""];
    private static readonly string[] Dortyper = ["Tre", "Tre", "Stål", "Aluminium", "Glass"];

    private async Task<List<Prosjekt>> ProsjekterAsync(List<Kunde> kunder, Bruker? admin, List<Bruker> montorer, List<Component> varer)
    {
        var liste = new List<Prosjekt>();
        for (var p = 0; p < ProsjektListe.Length; p++)
        {
            var plan = ProsjektListe[p];
            var kunde = kunder[plan.Kunde];
            var start = _idag.AddDays(_r.Next(-120, 40));
            var prosjekt = new Prosjekt
            {
                Navn = plan.Navn,
                KundeId = kunde.Id,
                Adresse = plan.Adresse,
                Postnr = plan.Postnr,
                Sted = plan.Sted,
                Kontaktperson = kunde.Kontaktperson,
                Telefon = kunde.Telefon,
                Epost = kunde.Epost,
                Type = plan.Type,
                Status = plan.Status,
                Notater = Merke,
                ProsjektlederId = admin?.Id,
                AnsvarligMontorId = montorer.Count == 0 ? null : montorer[p % montorer.Count].Id,
                StartDato = start,
                MontasjestartDato = start.AddDays(14),
                OverleveringsfristDato = start.AddDays(70),
                Tilbudsfrist = plan.Status is ProsjektStatus.Aktiv or ProsjektStatus.Registrert ? _idag.AddDays(_r.Next(3, 20)) : null,
                OverlevertDato = plan.Status is ProsjektStatus.Overlevert or ProsjektStatus.Avsluttet ? _idag.AddDays(-_r.Next(5, 60)) : null,
                OpprettetDato = start.AddDays(-30).ToUniversalTime(),
            };

            var beslag = varer.Count == 0 ? [] : varer.Skip(p * 3 % Math.Max(1, varer.Count - 8)).Take(8).ToList();
            for (var d = 1; d <= plan.Dorer; d++)
            {
                var etasje = 1 + (d - 1) / 6;
                var brann = Brann[_r.Next(Brann.Length)];
                var dor = new Dor
                {
                    Dornummer = $"{etasje}{(d - 1) % 6 + 1:00}",
                    Etasje = etasje.ToString(),
                    Romnr = $"{etasje}0{(d - 1) % 6 + 1}",
                    DorTil = Rom[_r.Next(Rom.Length)],
                    Bredde = _r.Next(0, 3) switch { 0 => 900, 1 => 1000, _ => 1190 },
                    Hoyde = 2100,
                    Slagretning = _r.Next(2) == 0 ? "Venstre" : "Høyre",
                    Brann = brann.Length == 0 ? null : brann,
                    Dortype = Dortyper[_r.Next(Dortyper.Length)],
                };
                var montert = plan.Status is ProsjektStatus.Overlevert or ProsjektStatus.Avsluttet;
                foreach (var v in beslag.OrderBy(_ => _r.Next()).Take(_r.Next(3, 7)))
                {
                    dor.Komponenter.Add(new DorKomponent { ComponentId = v.Id, Antall = 1, Montert = montert, MontertDato = montert ? _idag.AddDays(-_r.Next(5, 60)) : null });
                }
                prosjekt.Dorer.Add(dor);
            }

            db.Prosjekter.Add(prosjekt);
            liste.Add(prosjekt);
        }
        await db.SaveChangesAsync();

        // Entreprise der tre entreprenører får hvert sitt tilbud på samme prosjekt.
        var entreprise = liste[5];
        foreach (var k in new[] { 5, 6, 7 })
        {
            db.ProsjektTilbudKunder.Add(new ProsjektTilbudKunde { ProsjektId = entreprise.Id, KundeId = kunder[k].Id });
        }
        await db.SaveChangesAsync();
        return liste;
    }

    // ---------- Tilbud ----------

    private async Task<List<Tilbud>> TilbudAsync(List<Prosjekt> prosjekter, List<Kunde> kunder, List<Component> varer)
    {
        var liste = new List<Tilbud>();
        Tilbud Lag(Prosjekt p, Kunde k, string tittel, EndringsmeldingStatus status, int dagerSiden, TilbudType type = TilbudType.Tilbud)
        {
            var opprettet = _idag.AddDays(-dagerSiden);
            var t = new Tilbud
            {
                ProsjektId = p.Id,
                KundeId = k.Id,
                Tittel = tittel,
                Type = type,
                Status = status,
                ForesporselBeskrivelse = $"Forespørsel fra {k.Kontaktperson} om {tittel.ToLowerInvariant()}.",
                KontaktpersonNavn = k.Kontaktperson,
                KontaktpersonTelefon = k.Telefon,
                KontaktpersonEpost = k.Epost,
                GyldigTil = opprettet.AddDays(30),
                Leveringstid = "2–3 uker etter bestilling",
                PrisType = TilbudPrisType.Dekningsgrad,
                Prosentsats = 35,
                Timepris = 950,
                OpprettetDato = opprettet.ToUniversalTime(),
                SendtDato = status == EndringsmeldingStatus.Utkast ? null : opprettet.AddDays(2).ToUniversalTime(),
                GodkjentDato = status == EndringsmeldingStatus.Godkjent ? opprettet.AddDays(_r.Next(4, 12)).ToUniversalTime() : null,
            };
            var linjer = varer.Count == 0 ? [] : varer.OrderBy(_ => _r.Next()).Take(_r.Next(4, 10)).ToList();
            var nr = 0;
            foreach (var v in linjer)
            {
                var inn = v.PrisNetto ?? 0;
                t.Linjer.Add(new TilbudLinje
                {
                    ComponentId = v.Id,
                    Navn = v.Navn,
                    Innpris = inn,
                    PrisVeiledende = v.PrisVeiledende,
                    Utpris = Math.Round(inn / 0.65m, 2),
                    Antall = _r.Next(1, 12),
                    Enhet = v.Enhet,
                    MontasjeMinutter = _r.Next(1, 5) * 15,
                    Rekkefolge = nr++,
                });
            }
            if (t.Linjer.Count == 0)
            {
                t.Linjer.Add(new TilbudLinje { Navn = "Montasje og prosjektledelse", Innpris = 0, Utpris = 950, Antall = 8, Enhet = "Time" });
            }
            db.Tilbud.Add(t);
            liste.Add(t);
            return t;
        }

        Kunde K(Prosjekt p) => kunder.First(k => k.Id == p.KundeId);

        var planer = new (int Prosjekt, string Tittel, EndringsmeldingStatus Status, int Dager)[]
        {
            (0, "Nye låskasser og sylindre", EndringsmeldingStatus.Godkjent, 70),
            (0, "Adgangskontroll hovedinngang og trapperom", EndringsmeldingStatus.Godkjent, 55),
            (1, "Lås og beslag nybygg", EndringsmeldingStatus.SendtTilKunde, 9),
            (2, "Rømningsbeslag og dørlukkere", EndringsmeldingStatus.Godkjent, 60),
            (3, "Hovednøkkelsystem 48 leiligheter", EndringsmeldingStatus.Godkjent, 110),
            (4, "Dørautomatikk inngangsparti", EndringsmeldingStatus.Utkast, 2),
            (6, "Adgangskontroll 16 dører", EndringsmeldingStatus.Godkjent, 45),
            (7, "Ombygging 3. etasje", EndringsmeldingStatus.Godkjent, 140),
            (8, "Sikring av hvelv og tekniske rom", EndringsmeldingStatus.Avslatt, 50),
            (9, "Låser og beslag servicebygg", EndringsmeldingStatus.Utkast, 4),
            (10, "Ny adgangskontroll med mobilnøkkel", EndringsmeldingStatus.Utkast, 1),
        };
        foreach (var (pi, tittel, status, dager) in planer)
        {
            Lag(prosjekter[pi], K(prosjekter[pi]), tittel, status, dager);
            await db.SaveChangesAsync();
        }

        // Entreprisen: samme prosjekt, tre entreprenører får hvert sitt tilbud.
        var entreprise = prosjekter[5];
        foreach (var (ki, status) in new[] { (5, EndringsmeldingStatus.SendtTilKunde), (6, EndringsmeldingStatus.SendtTilKunde), (7, EndringsmeldingStatus.Avslatt) })
        {
            Lag(entreprise, kunder[ki], "Lås, beslag og ADK – boligblokk", status, 12);
            await db.SaveChangesAsync();
        }

        // Endringsmeldinger på prosjekter som er i gang.
        Lag(prosjekter[0], K(prosjekter[0]), "Tillegg: kortleser på bakdør", EndringsmeldingStatus.Godkjent, 20, TilbudType.Endringsmelding);
        Lag(prosjekter[2], K(prosjekter[2]), "Tillegg: magnetkontakter gymsal", EndringsmeldingStatus.SendtTilKunde, 6, TilbudType.Endringsmelding);
        await db.SaveChangesAsync();

        // Mindre tilbud direkte til privatpersoner og bedrifter, uten egne prosjekter med dører.
        var smaa = new (int Kunde, string Tittel, EndringsmeldingStatus Status, int Dager)[]
        {
            (13, "Bytte av lås og sylinder ytterdør", EndringsmeldingStatus.Godkjent, 15),
            (14, "Sikring av bod og garasje", EndringsmeldingStatus.SendtTilKunde, 5),
            (12, "Ny lås på medisinrom", EndringsmeldingStatus.Godkjent, 25),
            (10, "Nøkkelbokser og hengelåser", EndringsmeldingStatus.Avslatt, 40),
            (1, "Serviceavtale dørautomatikk", EndringsmeldingStatus.SendtTilKunde, 3),
            (9, "Ekstra nøkler og omkoding", EndringsmeldingStatus.Utkast, 1),
        };
        foreach (var (ki, tittel, status, dager) in smaa)
        {
            var kunde = kunder[ki];
            var p = new Prosjekt
            {
                Navn = $"{kunde.Navn} – {tittel.ToLowerInvariant()}",
                KundeId = kunde.Id,
                Adresse = kunde.Adresse,
                Postnr = kunde.Postnr,
                Sted = kunde.Sted,
                Kontaktperson = kunde.Kontaktperson,
                Telefon = kunde.Telefon,
                Epost = kunde.Epost,
                Type = ProsjektType.Service,
                Status = status switch
                {
                    EndringsmeldingStatus.Godkjent => ProsjektStatus.UnderArbeid,
                    EndringsmeldingStatus.SendtTilKunde => ProsjektStatus.Tilbud,
                    EndringsmeldingStatus.Avslatt => ProsjektStatus.TilbudAvslatt,
                    _ => ProsjektStatus.Aktiv,
                },
                Notater = Merke,
            };
            db.Prosjekter.Add(p);
            await db.SaveChangesAsync();
            prosjekter.Add(p);
            Lag(p, kunde, tittel, status, dager);
            await db.SaveChangesAsync();
        }
        return liste;
    }

    // ---------- Arbeidsordre ----------

    private async Task<(List<Arbeidsordre>, int Timer)> ArbeidsordreAsync(List<Kunde> kunder, List<Prosjekt> prosjekter, List<Tilbud> tilbud,
        Bruker? admin, List<Bruker> montorer, List<Component> varer)
    {
        var plan = new (string Tittel, ArbeidsordreStatus Status, int Dag, ArbeidsordrePrioritet Prioritet)[]
        {
            ("Lås går tregt på hovedinngang", ArbeidsordreStatus.Ny, 3, ArbeidsordrePrioritet.Normal),
            ("Montere nøkkelboks", ArbeidsordreStatus.Ny, 6, ArbeidsordrePrioritet.Lav),
            ("Dørlukker lekker olje", ArbeidsordreStatus.Ny, 2, ArbeidsordrePrioritet.Hoy),
            ("Kortleser svarer ikke", ArbeidsordreStatus.Ny, 1, ArbeidsordrePrioritet.Kritisk),
            ("Bytte sylinder etter tapt nøkkel", ArbeidsordreStatus.Ny, 4, ArbeidsordrePrioritet.Normal),
            ("Montere låskasser 1. etasje", ArbeidsordreStatus.Planlagt, 5, ArbeidsordrePrioritet.Normal),
            ("Montere rømningsbeslag", ArbeidsordreStatus.Planlagt, 8, ArbeidsordrePrioritet.Normal),
            ("Programmering av adgangskontroll", ArbeidsordreStatus.Planlagt, 10, ArbeidsordrePrioritet.Normal),
            ("Befaring automatikk inngangsparti", ArbeidsordreStatus.Planlagt, 3, ArbeidsordrePrioritet.Normal),
            ("Service dørautomatikk", ArbeidsordreStatus.Planlagt, 12, ArbeidsordrePrioritet.Lav),
            ("Montere magnetkontakter", ArbeidsordreStatus.Klar, 2, ArbeidsordrePrioritet.Normal),
            ("Levere nøkler til styret", ArbeidsordreStatus.Klar, 1, ArbeidsordrePrioritet.Normal),
            ("Bytte vrider og skilt", ArbeidsordreStatus.Klar, 4, ArbeidsordrePrioritet.Normal),
            ("Montere låskasser 2. etasje", ArbeidsordreStatus.Pagaende, 0, ArbeidsordrePrioritet.Normal),
            ("Trekke kabel til kortlesere", ArbeidsordreStatus.Pagaende, 0, ArbeidsordrePrioritet.Normal),
            ("Montere dørautomatikk", ArbeidsordreStatus.Pagaende, -1, ArbeidsordrePrioritet.Hoy),
            ("Feilsøking alarm på dør 104", ArbeidsordreStatus.Pagaende, 0, ArbeidsordrePrioritet.Hoy),
            ("Bytte lås og sylinder ytterdør", ArbeidsordreStatus.Pagaende, 0, ArbeidsordrePrioritet.Normal),
            ("Montere hovednøkkelsystem", ArbeidsordreStatus.Ferdig, -6, ArbeidsordrePrioritet.Normal),
            ("Montere rømningsbeslag 2. etasje", ArbeidsordreStatus.Ferdig, -3, ArbeidsordrePrioritet.Normal),
            ("Ny lås på medisinrom", ArbeidsordreStatus.Ferdig, -2, ArbeidsordrePrioritet.Normal),
            ("Justere dørlukkere", ArbeidsordreStatus.Ferdig, -4, ArbeidsordrePrioritet.Lav),
            ("Montere kortlesere", ArbeidsordreStatus.Ferdig, -8, ArbeidsordrePrioritet.Normal),
            ("Akutt: innbrudd, ny lås", ArbeidsordreStatus.Ferdig, -1, ArbeidsordrePrioritet.Kritisk),
            ("Montere låser ombygging 3. etasje", ArbeidsordreStatus.Fakturert, -40, ArbeidsordrePrioritet.Normal),
            ("Service dørautomatikk", ArbeidsordreStatus.Fakturert, -30, ArbeidsordrePrioritet.Normal),
            ("Omkoding av sylindre", ArbeidsordreStatus.Fakturert, -25, ArbeidsordrePrioritet.Normal),
            ("Bytte lås etter innbrudd", ArbeidsordreStatus.Fakturert, -20, ArbeidsordrePrioritet.Hoy),
            ("Montere nøkkelskap", ArbeidsordreStatus.Fakturert, -15, ArbeidsordrePrioritet.Lav),
            ("Levering og montering av hengelåser", ArbeidsordreStatus.Fakturert, -12, ArbeidsordrePrioritet.Normal),
        };

        var godkjente = tilbud.Where(t => t.Status == EndringsmeldingStatus.Godkjent).ToList();
        var liste = new List<Arbeidsordre>();
        var timer = 0;
        for (var i = 0; i < plan.Length; i++)
        {
            var (tittel, status, dag, prioritet) = plan[i];
            var fraTilbud = i % 3 == 0 && godkjente.Count > 0 ? godkjente[i / 3 % godkjente.Count] : null;
            var prosjekt = fraTilbud is not null ? prosjekter.First(p => p.Id == fraTilbud.ProsjektId)
                : i % 2 == 0 ? prosjekter[i % prosjekter.Count] : null;
            var kunde = prosjekt is not null ? kunder.First(k => k.Id == prosjekt.KundeId) : kunder[i % kunder.Count];
            var montor = montorer.Count == 0 ? null : montorer[i % montorer.Count];
            var dato = _idag.AddDays(dag).AddHours(7 + i % 3);

            var ordre = new Arbeidsordre
            {
                Tittel = tittel,
                Beskrivelse = $"{tittel}. Kontakt {kunde.Kontaktperson} ved ankomst.",
                KundeId = kunde.Id,
                ProsjektId = prosjekt?.Id,
                TilbudId = fraTilbud?.Id,
                Status = status,
                Prioritet = prioritet,
                Type = i % 4 == 0 ? ArbeidsordreType.Fastpris : ArbeidsordreType.TidMedgatt,
                EstimerteTimer = _r.Next(2, 16),
                Hentehylle = status is ArbeidsordreStatus.Klar or ArbeidsordreStatus.Planlagt ? $"{(char)('A' + i % 4)}{1 + i % 6}" : null,
                Referanse = Merke,
                PlanlagtDato = status == ArbeidsordreStatus.Ny ? null : dato,
                PlanlagtSlutt = status == ArbeidsordreStatus.Ny ? null : dato.AddHours(_r.Next(2, 8)),
                Adresse = prosjekt?.Adresse ?? kunde.Adresse,
                Postnr = prosjekt?.Postnr ?? kunde.Postnr,
                Sted = prosjekt?.Sted ?? kunde.Sted,
                Kontaktperson = kunde.Kontaktperson,
                AnsvarligMontorId = status == ArbeidsordreStatus.Ny && i % 2 == 1 ? null : montor?.Id,
                OpprettetDato = _idag.AddDays(Math.Min(dag, 0) - _r.Next(3, 20)).ToUniversalTime(),
                OpprettetAvBrukerId = admin?.Id,
                OpprettetAvNavn = admin?.Navn,
            };
            if (montorer.Count > 1 && i % 3 == 1)
            {
                ordre.Montorer.Add(new ArbeidsordreMontor { BrukerId = montorer[(i + 1) % montorer.Count].Id });
            }

            var ferdig = status is ArbeidsordreStatus.Ferdig or ArbeidsordreStatus.Fakturert;
            if (ferdig || status == ArbeidsordreStatus.Pagaende)
            {
                foreach (var v in varer.OrderBy(_ => _r.Next()).Take(varer.Count == 0 ? 0 : _r.Next(1, 5)))
                {
                    var inn = v.PrisNetto ?? 0;
                    ordre.Varer.Add(new ArbeidsordreVare
                    {
                        ComponentId = v.Id,
                        Navn = v.Navn,
                        Antall = _r.Next(1, 4),
                        Kostpris = inn,
                        Utpris = Math.Round(inn / 0.65m, 2),
                        Listepris = v.PrisVeiledende,
                        LagtTilAvBrukerId = montor?.Id,
                        LagtTilDato = dato,
                    });
                }
            }
            if (ferdig)
            {
                ordre.UtfortArbeid = $"{tittel} er utført og testet. Kunden er informert.";
                ordre.MontorFerdigmeldtDato = dato.AddHours(5);
                ordre.MontorFerdigmeldtAvBrukerId = montor?.Id;
                ordre.MontorFerdigmeldtAvNavn = montor?.Navn;
                ordre.FullfortDato = dato.AddHours(5);
                ordre.FullfortAvBrukerId = montor?.Id;
            }
            if (status == ArbeidsordreStatus.Fakturert)
            {
                ordre.FakturertDato = dato.AddDays(2);
                ordre.FakturertAvBrukerId = admin?.Id;
                ordre.FakturertAvNavn = admin?.Navn;
            }

            db.Arbeidsordre.Add(ordre);
            await db.SaveChangesAsync();
            liste.Add(ordre);

            // Timer på ordre som er i gang eller ferdige. Fakturerte timer er godkjent.
            if (montor is not null && (ferdig || status == ArbeidsordreStatus.Pagaende))
            {
                var dager = status == ArbeidsordreStatus.Pagaende ? 1 : _r.Next(1, 3);
                for (var d = 0; d < dager; d++)
                {
                    var start = TimeSpan.FromHours(7 + _r.Next(0, 2));
                    db.Timeregistreringer.Add(new Timeregistrering
                    {
                        ArbeidsordreId = ordre.Id,
                        MontorId = montor.Id,
                        Dato = dato.Date.AddDays(-d),
                        Start = start,
                        Slutt = start + TimeSpan.FromHours(_r.Next(3, 8)),
                        PauseMinutter = 30,
                        Kommentar = tittel,
                        Kilometer = _r.Next(0, 60),
                        Status = status == ArbeidsordreStatus.Fakturert ? TimeregistreringStatus.Godkjent : TimeregistreringStatus.Venter,
                        BehandletDato = status == ArbeidsordreStatus.Fakturert ? dato.AddDays(1) : null,
                        BehandletAvBrukerId = status == ArbeidsordreStatus.Fakturert ? admin?.Id : null,
                    });
                    timer++;
                }
            }
        }
        await db.SaveChangesAsync();

        // «Kjøpt selv» som venter på godkjenning, på to ordre som er i gang.
        var igang = liste.Where(o => o.Status == ArbeidsordreStatus.Pagaende).Take(2).ToList();
        foreach (var (o, navn, pris, butikk) in igang.Zip(new[] { ("Skruer og plugger", 189m, "Jula Egersund"), ("Kabelkanal 2 m", 249m, "Elektroimportøren Sandnes") })
                     .Select(x => (x.First, x.Second.Item1, x.Second.Item2, x.Second.Item3)))
        {
            var m = montorer.FirstOrDefault(b => b.Id == o.AnsvarligMontorId);
            db.MontorKjop.Add(new MontorKjop
            {
                ArbeidsordreId = o.Id,
                Navn = navn,
                Antall = 1,
                Pris = Math.Round(pris / 1.25m, 2),
                Butikk = butikk,
                BrukerId = m?.Id,
                BrukerNavn = m?.Navn,
                Registrert = DateTime.Now.AddHours(-_r.Next(1, 30)),
                Status = MontorKjopStatus.Venter,
            });
        }
        await db.SaveChangesAsync();
        return (liste, timer);
    }

    // ---------- Lager og bestillinger ----------

    private async Task<int> LagerAsync(List<Bruker> montorer, List<Prosjekt> prosjekter, List<Arbeidsordre> ordre, List<Component> varer)
    {
        var lagervarer = varer.Take(16).ToList();
        if (lagervarer.Count == 0)
        {
            return 0;
        }

        var lagerSvc = new LagerService(db);
        var hoved = await lagerSvc.HovedlagerAsync();
        var biler = new List<Lager>();
        for (var b = 0; b < Math.Min(2, montorer.Count); b++)
        {
            var bil = new Lager { Navn = $"Servicebil {b + 1}", Type = LagerType.Bil, AnsvarligBrukerId = montorer[b].Id };
            db.Lagre.Add(bil);
            biler.Add(bil);
        }
        await db.SaveChangesAsync();

        for (var i = 0; i < lagervarer.Count; i++)
        {
            var v = lagervarer[i];
            var minimum = _r.Next(3, 10);
            // To varer havner under minimum, så «Må bestilles» har noe å vise.
            var antall = i < 2 ? minimum - 2 : minimum + _r.Next(2, 30);
            v.Minimumsbeholdning ??= minimum;
            if (!await db.VareLagerplasser.AnyAsync(p => p.ComponentId == v.Id && p.LagerId == hoved.Id))
            {
                db.VareLagerplasser.Add(new VareLagerplass { ComponentId = v.Id, LagerId = hoved.Id, Hylle = $"{(char)('A' + i / 6)}-{i % 6 + 1:00}" });
            }
            await db.SaveChangesAsync();
            await lagerSvc.RegistrerAsync(v.Id, hoved.Id, Math.Max(antall, 1), LagerBevegelseType.Inngaende, Merke, null, null, v.PrisNetto);
        }

        // Bilene har fast beholdning av de vanligste varene. Servicebil 2 trenger påfyll.
        for (var b = 0; b < biler.Count; b++)
        {
            foreach (var v in lagervarer.Skip(2).Take(5))
            {
                db.VareLagerplasser.Add(new VareLagerplass { ComponentId = v.Id, LagerId = biler[b].Id, Minimum = 4 });
                await db.SaveChangesAsync();
                await lagerSvc.FlyttAsync(v.Id, hoved.Id, biler[b].Id, b == 1 ? 1 : 4, Merke, null, null);
            }
        }

        // Bestillinger hos leverandører i ulike statuser.
        var leverandorer = await db.Leverandorer.OrderBy(l => l.Id).Take(3).Select(l => new { l.Id, l.Navn }).ToListAsync();
        string LevNavn(int i) => leverandorer.Count > 0 ? leverandorer[i % leverandorer.Count].Navn : new[] { "ASSA ABLOY Opening Solutions", "Dormakaba Norge", "iLOQ Norge" }[i % 3];
        int? LevId(int i) => leverandorer.Count > 0 ? leverandorer[i % leverandorer.Count].Id : null;

        var neste = (await db.Innkjopsordrer.MaxAsync(o => (int?)o.Nummer) ?? 1000) + 1;
        var planer = new (InnkjopStatus Status, int SendtDager, int? LeveringDager, int? Prosjekt)[]
        {
            (InnkjopStatus.Sendt, -6, null, null),                // ikke bekreftet av leverandøren
            (InnkjopStatus.Bekreftet, -14, -3, 0),                // forsinket, en jobb venter
            (InnkjopStatus.Bekreftet, -4, 5, 6),                  // på vei
            (InnkjopStatus.Bekreftet, -9, 0, null),               // kommer i dag, klar til mottak
            (InnkjopStatus.Mottatt, -25, -18, 3),                 // tatt imot
        };
        var antallBestillinger = 0;
        for (var i = 0; i < planer.Length; i++)
        {
            var (status, sendt, levering, pi) = planer[i];
            var io = new Innkjopsordre
            {
                Nummer = neste++,
                LeverandorId = LevId(i),
                LeverandorNavn = LevNavn(i),
                LeverandorEpost = $"ordre{i + 1}@{EpostDomene}",
                LagerId = hoved.Id,
                ProsjektId = pi is int p && p < prosjekter.Count ? prosjekter[p].Id : null,
                Status = status,
                Opprettet = _idag.AddDays(sendt - 1),
                Sendt = _idag.AddDays(sendt),
                SendtTil = $"ordre{i + 1}@{EpostDomene}",
                OnsketLevering = _idag.AddDays(sendt + 7),
                BekreftetDato = status == InnkjopStatus.Sendt ? null : _idag.AddDays(sendt + 1),
                LeverandorOrdrenr = status == InnkjopStatus.Sendt ? null : $"SO-{_r.Next(100000, 999999)}",
                Notat = Merke,
            };
            foreach (var v in varer.Skip(16 + i * 3).Take(3).DefaultIfEmpty(lagervarer[i % lagervarer.Count]))
            {
                var antall = _r.Next(2, 12);
                io.Linjer.Add(new InnkjopsordreLinje
                {
                    ComponentId = v!.Id,
                    Varenummer = v.Produktkode,
                    Navn = v.Navn,
                    Enhet = v.Enhet,
                    Antall = antall,
                    Pris = v.PrisNetto ?? 0,
                    BekreftetAntall = status == InnkjopStatus.Sendt ? null : antall,
                    BekreftetPris = status == InnkjopStatus.Sendt ? null : v.PrisNetto,
                    BekreftetLevering = levering is int l ? _idag.AddDays(l) : null,
                    Mottatt = status == InnkjopStatus.Mottatt ? antall : 0,
                });
            }
            db.Innkjopsordrer.Add(io);
            await db.SaveChangesAsync();
            antallBestillinger++;

            if (status == InnkjopStatus.Mottatt)
            {
                foreach (var l in io.Linjer)
                {
                    await lagerSvc.RegistrerAsync(l.ComponentId, hoved.Id, l.Antall, LagerBevegelseType.Mottak, Merke, null, null, l.Pris, innkjopsordreId: io.Id);
                }
            }
        }

        // Forbruk fra lager på ferdige jobber, så historikken viser plukk.
        foreach (var o in ordre.Where(o => o.Status is ArbeidsordreStatus.Ferdig or ArbeidsordreStatus.Fakturert).Take(5))
        {
            var v = lagervarer[_r.Next(2, lagervarer.Count)];
            await lagerSvc.RegistrerAsync(v.Id, hoved.Id, -1, LagerBevegelseType.Forbruk, Merke, null, null, arbeidsordreId: o.Id, prosjektId: o.ProsjektId);
        }
        return antallBestillinger;
    }

    // ---------- Sletting ----------

    // Sletter alt som er merket som demodata. Varer som fikk lagerbeholdning blir stående som lagervarer,
    // men beholdningen fra demoen trekkes ut igjen.
    public async Task SlettAsync()
    {
        db.UtenVarsler = true;
        db.ChangeTracker.Clear();
        var kundeIder = await db.Kunder.Where(k => k.Notater == Merke).Select(k => k.Id).ToListAsync();
        var prosjektIder = await db.Prosjekter.Where(p => p.Notater == Merke).Select(p => p.Id).ToListAsync();
        var ordreIder = await db.Arbeidsordre.Where(o => o.Referanse == Merke).Select(o => o.Id).ToListAsync();
        var ioIder = await db.Innkjopsordrer.Where(o => o.Notat == Merke).Select(o => o.Id).ToListAsync();
        var demoBrukere = await db.Brukere.Where(b => b.Epost.EndsWith("@" + EpostDomene)).Select(b => b.Id).ToListAsync();
        var demoBiler = await db.Lagre.Where(l => l.Type == LagerType.Bil && l.Navn.StartsWith("Servicebil ")
            && !db.LagerBevegelser.Any(b => b.LagerId == l.Id && b.Notat != Merke)).Select(l => l.Id).ToListAsync();

        var berorteVarer = await db.LagerBevegelser
            .Where(b => b.Notat == Merke || (b.InnkjopsordreId != null && ioIder.Contains(b.InnkjopsordreId.Value)))
            .Select(b => b.ComponentId).Distinct().ToListAsync();

        await db.LagerBevegelser.Where(b => b.Notat == Merke
            || (b.InnkjopsordreId != null && ioIder.Contains(b.InnkjopsordreId.Value))
            || (b.ArbeidsordreId != null && ordreIder.Contains(b.ArbeidsordreId.Value))
            || demoBiler.Contains(b.LagerId)).ExecuteDeleteAsync();
        await db.InnkjopsordreLinjer.Where(l => ioIder.Contains(l.InnkjopsordreId)).ExecuteDeleteAsync();
        await db.Innkjopsordrer.Where(o => ioIder.Contains(o.Id)).ExecuteDeleteAsync();
        await db.VareLagerplasser.Where(p => demoBiler.Contains(p.LagerId)).ExecuteDeleteAsync();
        await db.LagerReservasjoner.Where(r => (r.ArbeidsordreId != null && ordreIder.Contains(r.ArbeidsordreId.Value))
            || (r.ProsjektId != null && prosjektIder.Contains(r.ProsjektId.Value)) || demoBiler.Contains(r.LagerId)).ExecuteDeleteAsync();
        await db.Lagre.Where(l => demoBiler.Contains(l.Id)).ExecuteDeleteAsync();

        await db.MontorKjop.Where(m => ordreIder.Contains(m.ArbeidsordreId)).ExecuteDeleteAsync();
        await db.Timeregistreringer.Where(t => ordreIder.Contains(t.ArbeidsordreId)).ExecuteDeleteAsync();
        await db.ArbeidsordreVarer.Where(v => ordreIder.Contains(v.ArbeidsordreId)).ExecuteDeleteAsync();
        await db.ArbeidsordreMontorer.Where(m => ordreIder.Contains(m.ArbeidsordreId)).ExecuteDeleteAsync();
        var ordre = await db.Arbeidsordre.Where(o => ordreIder.Contains(o.Id)).ToListAsync();
        db.Arbeidsordre.RemoveRange(ordre);
        await db.SaveChangesAsync();

        var tilbud = await db.Tilbud.Where(t => prosjektIder.Contains(t.ProsjektId)).ToListAsync();
        db.Tilbud.RemoveRange(tilbud);
        await db.SaveChangesAsync();

        var prosjekter = await db.Prosjekter.Include(p => p.Dorer).ThenInclude(d => d.Komponenter)
            .Where(p => prosjektIder.Contains(p.Id)).ToListAsync();
        await db.ProsjektTilbudKunder.Where(x => prosjektIder.Contains(x.ProsjektId) || kundeIder.Contains(x.KundeId)).ExecuteDeleteAsync();
        db.Prosjekter.RemoveRange(prosjekter);
        await db.SaveChangesAsync();

        var kunder = await db.Kunder.Include(k => k.Kontaktpersoner).Where(k => kundeIder.Contains(k.Id)).ToListAsync();
        db.Kunder.RemoveRange(kunder);
        await db.SaveChangesAsync();

        // Demo-montørene fjernes bare hvis de ikke er brukt på noe annet.
        var brukere = await db.Brukere.Where(b => demoBrukere.Contains(b.Id)
            && !db.Arbeidsordre.Any(o => o.AnsvarligMontorId == b.Id)
            && !db.Timeregistreringer.Any(t => t.MontorId == b.Id)).ToListAsync();
        db.Brukere.RemoveRange(brukere);
        await db.SaveChangesAsync();

        foreach (var id in berorteVarer)
        {
            var sum = await db.LagerBevegelser.Where(b => b.ComponentId == id).SumAsync(b => (int?)b.Antall) ?? 0;
            var vare = await db.Components.FirstOrDefaultAsync(c => c.Id == id);
            if (vare is not null)
            {
                vare.Lagerantall = sum;
            }
        }
        await db.SaveChangesAsync();
    }
}
