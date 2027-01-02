using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Data;

public class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : DbContext(options)
{
    // ---- Skjulte brukere (eier/support) ----
    // Konteksten fra DI får tjenestene, slik at den vet hvem som er innlogget.
    // Skjulte brukere filtreres bort for andre innloggede brukere i portalen.
    // Uten innlogget bruker (innlogging, bakgrunnsjobber, adminportalen og
    // kontekster laget med new) er filteret av, så innlogging virker som før.
    private readonly IServiceProvider? _tjenester;
    private int? _innloggetBrukerId;

    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options, IServiceProvider tjenester) : this(options)
    {
        _tjenester = tjenester;
    }

    // ---- Låst versjon av et prosjekt (Services/LaastVersjon) ----
    // Når en låst versjon vises, skal ingenting i portalen kunne endres derfra.
    public (int ProsjektId, int Nr)? LaastVersjon { get; internal set; }
    internal string? ApenKobling { get; set; }

    /// Egen kontekst mot de ekte tabellene, også mens en låst versjon vises.
    public ApplicationDbContext UtenVersjon() => new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseSqlite(LaastVersjon is null ? Database.GetConnectionString() : ApenKobling, o => o.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery))
        .AddInterceptors(new SqliteUnicodeFunctionsInterceptor()).Options) { _innloggetBrukerId = InnloggetBrukerId };

    // Brukerens egne valg og notater hører ikke til prosjektet og lagres som vanlig.
    private void ForkastNaarLaast()
    {
        if (LaastVersjon is null)
        {
            return;
        }
        foreach (var e in ChangeTracker.Entries().Where(e => e.Entity is not (Bruker or Notat)).ToList())
        {
            if (e.State == EntityState.Added)
            {
                e.State = EntityState.Detached;
            }
            else if (e.State is EntityState.Modified or EntityState.Deleted)
            {
                e.CurrentValues.SetValues(e.OriginalValues);
                e.State = EntityState.Unchanged;
            }
        }
    }

    public int? InnloggetBrukerId => _innloggetBrukerId ??= FinnInnloggetBruker();

    private int? FinnInnloggetBruker()
    {
        if (_tjenester is null) return null;
        System.Security.Claims.ClaimsPrincipal? bruker = null;
        try
        {
            bruker = _tjenester.GetService(typeof(Microsoft.AspNetCore.Http.IHttpContextAccessor)) is Microsoft.AspNetCore.Http.IHttpContextAccessor h ? h.HttpContext?.User : null;
            if (bruker?.Identity?.IsAuthenticated != true
                && _tjenester.GetService(typeof(Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider)) is Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider asp)
            {
                var oppgave = asp.GetAuthenticationStateAsync();
                if (oppgave.IsCompletedSuccessfully) bruker = oppgave.Result.User;
            }
        }
        catch (InvalidOperationException)
        {
            // Utenfor en Blazor-krets er autentiseringstilstanden ikke satt.
        }
        return int.TryParse(bruker?.FindFirst("BrukerId")?.Value, out var id) ? id : null;
    }

    // Brukes i LINQ-spørringer (f.eks. SokResultat.razor) for å filtrere
    // tekstsøk I DATABASEN i stedet for å måtte hente hele tabellen til
    // minnet først - EF Core sin Sqlite-provider kan ikke oversette
    // string.Contains(x, StringComparison.OrdinalIgnoreCase) til SQL, og
    // SQLite sin egen innebygde LIKE er kun case-insensitiv for a-z/A-Z, ikke
    // æøå. Mappet til en egen SQL-funksjon (se SqliteUnicodeFunctionsInterceptor)
    // som kjører EKSAKT samme .NET-sammenligning som før - oppfører seg
    // identisk, bare filtrert under selve databasescanet i stedet for etterpå.
    // Kalles ALDRI direkte fra C# (kun inne i LINQ-spørringer som oversettes
    // til SQL) - kastes derfor hvis den noen gang skulle bli kalt direkte.
    public static bool InneholderUavhengigAvStorForbokstav(string? tekst, string? sok) =>
        throw new NotSupportedException($"{nameof(InneholderUavhengigAvStorForbokstav)} skal kun brukes inne i LINQ-spørringer mot databasen.");


    public DbSet<RequirementDimension> RequirementDimensions => Set<RequirementDimension>();
    public DbSet<RequirementValue> RequirementValues => Set<RequirementValue>();
    public DbSet<ComponentType> ComponentTypes => Set<ComponentType>();
    public DbSet<SkisseRegel> SkisseRegler => Set<SkisseRegel>();
    public DbSet<SkisseRegelType> SkisseRegelTyper => Set<SkisseRegelType>();
    public DbSet<Component> Components => Set<Component>();
    public DbSet<Package> Packages => Set<Package>();
    public DbSet<PackageRequirement> PackageRequirements => Set<PackageRequirement>();
    public DbSet<PackageComponent> PackageComponents => Set<PackageComponent>();
    public DbSet<DoorEnvironmentDocument> DoorEnvironmentDocuments => Set<DoorEnvironmentDocument>();
    public DbSet<Befaring> Befaringer => Set<Befaring>();
    public DbSet<BefaringDorfelt> BefaringDorfelt => Set<BefaringDorfelt>();
    public DbSet<BefaringLassystem> BefaringLassystemer => Set<BefaringLassystem>();
    public DbSet<BefaringDorfeltBilde> BefaringDorfeltBilder => Set<BefaringDorfeltBilde>();
    public DbSet<BefaringPdf> BefaringPdfer => Set<BefaringPdf>();
    public DbSet<BefaringVedlegg> BefaringVedlegg => Set<BefaringVedlegg>();
    public DbSet<GuideSide> GuideSider => Set<GuideSide>();
    public DbSet<Nokkelsystem> Nokkelsystemer => Set<Nokkelsystem>();
    public DbSet<Rekvirent> Rekvirenter => Set<Rekvirent>();
    public DbSet<SystemVedlegg> SystemVedlegg => Set<SystemVedlegg>();
    public DbSet<NokkelKvittering> NokkelKvitteringer => Set<NokkelKvittering>();
    public DbSet<NokkelsystemHendelse> NokkelsystemHendelser => Set<NokkelsystemHendelse>();
    public DbSet<Prisoverslag> Prisoverslag => Set<Prisoverslag>();
    public DbSet<PrisoverslagLinje> PrisoverslagLinjer => Set<PrisoverslagLinje>();
    public DbSet<LasUtskifting> LasUtskiftinger => Set<LasUtskifting>();
    public DbSet<Prosjekt> Prosjekter => Set<Prosjekt>();
    public DbSet<ProsjektVedlegg> ProsjektVedlegg => Set<ProsjektVedlegg>();
    public DbSet<ProsjektMappe> ProsjektMapper => Set<ProsjektMappe>();
    public DbSet<ProsjektLenke> ProsjektLenker => Set<ProsjektLenke>();
    public DbSet<Plantegning> Plantegninger => Set<Plantegning>();
    public DbSet<ProsjektTilbudKunde> ProsjektTilbudKunder => Set<ProsjektTilbudKunde>();
    public DbSet<ProsjektRevisjon> ProsjektRevisjoner => Set<ProsjektRevisjon>();
    public DbSet<PlantegningRevisjon> PlantegningRevisjoner => Set<PlantegningRevisjon>();
    public DbSet<PlantegningBrann> PlantegningBranntegninger => Set<PlantegningBrann>();
    public DbSet<ProsjektByggetrinn> ProsjektByggetrinn => Set<ProsjektByggetrinn>();
    public DbSet<Dor> Dorer => Set<Dor>();
    public DbSet<DorKomponent> DorKomponenter => Set<DorKomponent>();
    public DbSet<DorFunksjon> DorFunksjoner => Set<DorFunksjon>();
    public DbSet<Tilbud> Tilbud => Set<Tilbud>();
    public DbSet<PrisKode> PrisKoder => Set<PrisKode>();
    public DbSet<TilbudKodeLinje> TilbudKodeLinjer => Set<TilbudKodeLinje>();
    public DbSet<ArbeidsordreKodeLinje> ArbeidsordreKodeLinjer => Set<ArbeidsordreKodeLinje>();
    public DbSet<TilbudHendelse> TilbudHendelser => Set<TilbudHendelse>();
    public DbSet<TilbudUtsending> TilbudUtsendinger => Set<TilbudUtsending>();
    public DbSet<TilbudMelding> TilbudMeldinger => Set<TilbudMelding>();
    public DbSet<TilbudMeldingFil> TilbudMeldingFiler => Set<TilbudMeldingFil>();
    public DbSet<TilbudLinje> TilbudLinjer => Set<TilbudLinje>();
    public DbSet<MonteringLinje> MonteringLinjer => Set<MonteringLinje>();
    public DbSet<ServiceMinuttLinje> ServiceMinuttLinjer => Set<ServiceMinuttLinje>();
    public DbSet<ServiceKategoriPris> ServiceKategoriPriser => Set<ServiceKategoriPris>();
    public DbSet<ServicePrisRegel> ServicePrisRegler => Set<ServicePrisRegel>();
    public DbSet<ServicePrisKategori> ServicePrisKategorier => Set<ServicePrisKategori>();
    public DbSet<ServiceTilleggMal> ServiceTilleggMaler => Set<ServiceTilleggMal>();
    public DbSet<ServiceavtaleLinje> ServiceavtaleLinjer => Set<ServiceavtaleLinje>();
    public DbSet<ServicePrisRegelBetingelse> ServicePrisRegelBetingelser => Set<ServicePrisRegelBetingelse>();
    public DbSet<ServicePrisRegelVersjon> ServicePrisRegelVersjoner => Set<ServicePrisRegelVersjon>();
    public DbSet<DorKomponentLogg> DorKomponentLogger => Set<DorKomponentLogg>();
    public DbSet<ServicerundeDor> ServicerundeDorer => Set<ServicerundeDor>();
    public DbSet<ServicerundeDorPunkt> ServicerundeDorPunkter => Set<ServicerundeDorPunkt>();
    public DbSet<ServiceKontrollpunkt> ServiceKontrollpunkter => Set<ServiceKontrollpunkt>();

    // Settes av siden som lagrer (f.eks. dørkortet) så komponentloggen får med
    // hvem som gjorde det og eventuelt hvorfor ("Byttet ... med ...").
    public int? LoggBrukerId { get; set; }
    public string? LoggMerknad { get; set; }
    public DbSet<DorHendelse> DorHendelser => Set<DorHendelse>();
    public DbSet<Nyhet> Nyheter => Set<Nyhet>();
    public DbSet<Kunngjoring> Kunngjoringer => Set<Kunngjoring>();
    public DbSet<KunngjoringLike> KunngjoringLikes => Set<KunngjoringLike>();
    public DbSet<KunngjoringKommentar> KunngjoringKommentarer => Set<KunngjoringKommentar>();
    public DbSet<KunngjoringPamelding> KunngjoringPameldinger => Set<KunngjoringPamelding>();
    public DbSet<Fellesskap> Fellesskap => Set<Fellesskap>();
    public DbSet<FellesskapMedlem> FellesskapMedlemmer => Set<FellesskapMedlem>();
    public DbSet<KunngjoringBekreftelse> KunngjoringBekreftelser => Set<KunngjoringBekreftelse>();
    public DbSet<KunngjoringVisning> KunngjoringVisninger => Set<KunngjoringVisning>();
    public DbSet<AvstemningValg> AvstemningValg => Set<AvstemningValg>();
    public DbSet<AvstemningStemme> AvstemningStemmer => Set<AvstemningStemme>();
    public DbSet<ServiceVarselSendt> ServiceVarselSendt => Set<ServiceVarselSendt>();
    public DbSet<Foresporsel> Foresporsler => Set<Foresporsel>();
    public DbSet<ForesporselMedia> ForesporselMedia => Set<ForesporselMedia>();
    public DbSet<ForesporselNotat> ForesporselNotater => Set<ForesporselNotat>();
    public DbSet<ToDoOppgave> ToDoOppgaver => Set<ToDoOppgave>();
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<TicketHendelse> TicketHendelser => Set<TicketHendelse>();
    public DbSet<TicketMedia> TicketMedia => Set<TicketMedia>();
    public DbSet<TicketKategori> TicketKategorier => Set<TicketKategori>();
    public DbSet<DatabaseBackup> DatabaseBackuper => Set<DatabaseBackup>();
    public DbSet<Notat> Notater => Set<Notat>();
    public DbSet<PlanlagtPrisendring> PlanlagtePrisendringer => Set<PlanlagtPrisendring>();
    public DbSet<Importhistorikk> Importhistorikk => Set<Importhistorikk>();
    public DbSet<Bruker> Brukere => Set<Bruker>();
    public DbSet<BrukerBilde> BrukerBilder => Set<BrukerBilde>();
    public DbSet<Snarvei> Snarveier => Set<Snarvei>();
    public DbSet<BrukerPasswordResetToken> BrukerPasswordResetTokener => Set<BrukerPasswordResetToken>();
    public DbSet<Nummerserie> Nummerserier => Set<Nummerserie>();
    public DbSet<Avdeling> Avdelinger => Set<Avdeling>();
    public DbSet<Arbeidsordre> Arbeidsordre => Set<Arbeidsordre>();
    public DbSet<Timeregistrering> Timeregistreringer => Set<Timeregistrering>();
    public DbSet<AktivTimeOkt> AktiveTimeOkter => Set<AktivTimeOkt>();
    public DbSet<Kunde> Kunder => Set<Kunde>();
    public DbSet<DorIdMal> DorIdMaler => Set<DorIdMal>();
    public DbSet<TilbudForside> TilbudForsider => Set<TilbudForside>();
    public DbSet<TilbudBilde> TilbudBilder => Set<TilbudBilde>();
    public DbSet<FdvVedlegg> FdvVedlegg => Set<FdvVedlegg>();
    public DbSet<PlukklisteLinje> PlukklisteLinjer => Set<PlukklisteLinje>();
    public DbSet<Nokkel> Nokler => Set<Nokkel>();
    public DbSet<NokkelSylinder> NokkelSylindere => Set<NokkelSylinder>();
    public DbSet<ElektroTilbud> ElektroTilbud => Set<ElektroTilbud>();
    public DbSet<ElektroMelding> ElektroMeldinger => Set<ElektroMelding>();
    public DbSet<ElektroProdukt> ElektroProdukter => Set<ElektroProdukt>();
    public DbSet<ElektroPakke> ElektroPakker => Set<ElektroPakke>();
    public DbSet<ElektroOppsett> ElektroOppsett => Set<ElektroOppsett>();
    public DbSet<ElektroTegning> ElektroTegninger => Set<ElektroTegning>();
    public DbSet<ElektroFil> ElektroFiler => Set<ElektroFil>();
    public DbSet<ElektroTegneoppsett> ElektroTegneoppsett => Set<ElektroTegneoppsett>();
    public DbSet<LasplanReserve> LasplanReserver => Set<LasplanReserve>();
    public DbSet<NokkelLasplanReserve> NokkelLasplanReserver => Set<NokkelLasplanReserve>();
    public DbSet<Servicehenvendelse> Servicehenvendelser => Set<Servicehenvendelse>();
    public DbSet<ServicehenvendelseBilde> ServicehenvendelseBilder => Set<ServicehenvendelseBilde>();
    public DbSet<SjekklisteMal> SjekklisteMaler => Set<SjekklisteMal>();
    public DbSet<Rabattgruppe> Rabattgrupper => Set<Rabattgruppe>();
    public DbSet<Produktgruppe> Produktgrupper => Set<Produktgruppe>();
    public DbSet<KundeRabatt> KundeRabatter => Set<KundeRabatt>();
    public DbSet<KundeLisens> KundeLisenser => Set<KundeLisens>();
    public DbSet<KundeKontaktperson> KundeKontaktpersoner => Set<KundeKontaktperson>();
    public DbSet<KundeDokument> KundeDokumenter => Set<KundeDokument>();
    public DbSet<KundeHendelse> KundeHendelser => Set<KundeHendelse>();
    public DbSet<LisensVarselSendt> LisensVarselSendt => Set<LisensVarselSendt>();
    public DbSet<SjekklistePunkt> SjekklistePunkter => Set<SjekklistePunkt>();
    public DbSet<ArbeidsordreSjekkpunkt> ArbeidsordreSjekkpunkter => Set<ArbeidsordreSjekkpunkt>();
    public DbSet<PrisHistorikk> PrisHistorikk => Set<PrisHistorikk>();

    // Lagerstyring (tilleggsmodul) - se Models/Lagerstyring.cs.
    public DbSet<Lager> Lagre => Set<Lager>();
    public DbSet<LagerBevegelse> LagerBevegelser => Set<LagerBevegelse>();
    public DbSet<VareLagerplass> VareLagerplasser => Set<VareLagerplass>();
    public DbSet<Varetelling> Varetellinger => Set<Varetelling>();
    public DbSet<PafyllBestilling> PafyllBestillinger => Set<PafyllBestilling>();
    public DbSet<PafyllLinje> PafyllLinjer => Set<PafyllLinje>();
    public DbSet<VaretellingLinje> VaretellingLinjer => Set<VaretellingLinje>();
    public DbSet<Innkjopsordre> Innkjopsordrer => Set<Innkjopsordre>();
    public DbSet<InnkjopsordreLinje> InnkjopsordreLinjer => Set<InnkjopsordreLinje>();
    public DbSet<InnkjopsordreFil> InnkjopsordreFiler => Set<InnkjopsordreFil>();
    public DbSet<InnkjopBilag> InnkjopBilag => Set<InnkjopBilag>();
    public DbSet<LagerReservasjon> LagerReservasjoner => Set<LagerReservasjon>();
    public DbSet<MontorKjop> MontorKjop => Set<MontorKjop>();
    public DbSet<LagerInnstillinger> LagerInnstillinger => Set<LagerInnstillinger>();
    public DbSet<OkonomiInnstillinger> OkonomiInnstillinger => Set<OkonomiInnstillinger>();
    public DbSet<SikkerhetInnstillinger> SikkerhetInnstillinger => Set<SikkerhetInnstillinger>();
    public DbSet<VedleggOppsett> VedleggOppsett => Set<VedleggOppsett>();
    public DbSet<TilbudForsideOppsett> TilbudForsideOppsett => Set<TilbudForsideOppsett>();
    public DbSet<OrdrebekreftelseMal> OrdrebekreftelseMaler => Set<OrdrebekreftelseMal>();
    public DbSet<TilbudBudsjett> TilbudBudsjetter => Set<TilbudBudsjett>();
    public DbSet<ProsjektEtterkalkyle> ProsjektEtterkalkyler => Set<ProsjektEtterkalkyle>();
    public DbSet<ProsjektAkonto> ProsjektAkontoer => Set<ProsjektAkonto>();
    public DbSet<ProsjektBudsjettJustering> ProsjektBudsjettJusteringer => Set<ProsjektBudsjettJustering>();
    public DbSet<ProsjektplanAktivitet> ProsjektplanAktiviteter => Set<ProsjektplanAktivitet>();
    public DbSet<ProsjektplanOppgave> ProsjektplanOppgaver => Set<ProsjektplanOppgave>();
    public DbSet<ProsjektRolle> ProsjektRoller => Set<ProsjektRolle>();
    public DbSet<AnsattTimekost> AnsattTimekost => Set<AnsattTimekost>();
    public DbSet<Avvik> Avvik => Set<Avvik>();
    public DbSet<AvvikMedia> AvvikMedia => Set<AvvikMedia>();
    public DbSet<AvvikKommentar> AvvikKommentarer => Set<AvvikKommentar>();
    public DbSet<Tilvalg> Tilvalg => Set<Tilvalg>();
    public DbSet<TilvalgAlternativ> TilvalgAlternativer => Set<TilvalgAlternativ>();
    public DbSet<TilvalgMal> TilvalgMaler => Set<TilvalgMal>();
    public DbSet<TilvalgMalAlternativ> TilvalgMalAlternativer => Set<TilvalgMalAlternativ>();
    public DbSet<DorMedia> DorMedia => Set<DorMedia>();
    public DbSet<PlanUtstyr> PlanUtstyr => Set<PlanUtstyr>();
    public DbSet<PlanForbindelse> PlanForbindelser => Set<PlanForbindelse>();
    public DbSet<Servicerunde> Servicerunder => Set<Servicerunde>();
    public DbSet<ServicerundeDel> ServicerundeDeler => Set<ServicerundeDel>();
    public DbSet<ServicerundeSjekklistepunkt> ServicerundeSjekklistepunkter => Set<ServicerundeSjekklistepunkt>();
    public DbSet<ServiceSjekkliste> ServiceSjekklister => Set<ServiceSjekkliste>();
    public DbSet<ServiceavtaleSjekkpunkt> ServiceavtaleSjekkpunkter => Set<ServiceavtaleSjekkpunkt>();
    public DbSet<ServicerundeSjekkpunkt> ServicerundeSjekkpunkter => Set<ServicerundeSjekkpunkt>();
    public DbSet<ServicerundeMedia> ServicerundeMedia => Set<ServicerundeMedia>();
    public DbSet<ArbeidsordreMedia> ArbeidsordreMedia => Set<ArbeidsordreMedia>();
    public DbSet<ArbeidsordreVare> ArbeidsordreVarer => Set<ArbeidsordreVare>();
    public DbSet<ArbeidsordreHylle> ArbeidsordreHyller => Set<ArbeidsordreHylle>();
    public DbSet<OrdreKreditering> OrdreKrediteringer => Set<OrdreKreditering>();
    public DbSet<OrdreKrediteringLinje> OrdreKrediteringLinjer => Set<OrdreKrediteringLinje>();
    public DbSet<ArbeidsordreTilbud> ArbeidsordreTilbud => Set<ArbeidsordreTilbud>();
    public DbSet<ArbeidsordreMontor> ArbeidsordreMontorer => Set<ArbeidsordreMontor>();
    public DbSet<SjekklistePdf> SjekklistePdfer => Set<SjekklistePdf>();
    public DbSet<KundeOppfolgingNotat> KundeOppfolgingNotater => Set<KundeOppfolgingNotat>();
    public DbSet<KundeOppfolging> KundeOppfolginger => Set<KundeOppfolging>();
    public DbSet<FravarSoknad> FravarSoknader => Set<FravarSoknad>();
    public DbSet<HjemmesideTekst> HjemmesideTekster => Set<HjemmesideTekst>();
    public DbSet<KoblingsKategori> KoblingsKategorier => Set<KoblingsKategori>();
    public DbSet<KoblingsSkjema> KoblingsSkjemaer => Set<KoblingsSkjema>();
    public DbSet<NedlastningsKategori> NedlastningsKategorier => Set<NedlastningsKategori>();
    public DbSet<NedlastningsFil> NedlastningsFiler => Set<NedlastningsFil>();
    public DbSet<KoblingsSymbol> KoblingsSymboler => Set<KoblingsSymbol>();
    public DbSet<KoblingsStrek> KoblingsStreker => Set<KoblingsStrek>();
    public DbSet<KoblingsSkjemaKomponent> KoblingsSkjemaKomponenter => Set<KoblingsSkjemaKomponent>();
    public DbSet<KoblingsSymbolBibliotek> KoblingsSymbolBibliotek => Set<KoblingsSymbolBibliotek>();
    public DbSet<LagretPdf> LagredePdfer => Set<LagretPdf>();
    public DbSet<Driftsmelding> Driftsmeldinger => Set<Driftsmelding>();
    public DbSet<DriftsmeldingMedia> DriftsmeldingMedia => Set<DriftsmeldingMedia>();
    public DbSet<CeGodkjenning> CeGodkjenninger => Set<CeGodkjenning>();
    public DbSet<CeGodkjenningMedia> CeGodkjenningMedia => Set<CeGodkjenningMedia>();
    public DbSet<CeMaleGrenseverdier> CeMaleGrenseverdier => Set<CeMaleGrenseverdier>();
    public DbSet<KasseVare> KasseVarer => Set<KasseVare>();
    public DbSet<KasseSalg> KasseSalg => Set<KasseSalg>();
    public DbSet<KasseSalgLinje> KasseSalgLinjer => Set<KasseSalgLinje>();
    public DbSet<KasseDagsoppgjor> KasseDagsoppgjor => Set<KasseDagsoppgjor>();
    public DbSet<KasseOppsett> KasseOppsett => Set<KasseOppsett>();
    public DbSet<Ressursplan> Ressursplaner => Set<Ressursplan>();
    public DbSet<UkeplanRad> UkeplanRader => Set<UkeplanRad>();
    public DbSet<UkeplanTimer> UkeplanTimer => Set<UkeplanTimer>();
    public DbSet<UkeplanKapasitet> UkeplanKapasitet => Set<UkeplanKapasitet>();
    public DbSet<UkeplanEndring> UkeplanEndringer => Set<UkeplanEndring>();
    public DbSet<TripletexSyncTilstand> TripletexSyncTilstand => Set<TripletexSyncTilstand>();
    public DbSet<Inntektskonto> Inntektskontoer => Set<Inntektskonto>();
    public DbSet<Leverandor> Leverandorer => Set<Leverandor>();
    public DbSet<ComponentLeverandor> ComponentLeverandorer => Set<ComponentLeverandor>();
    public DbSet<ComponentFdvDokument> ComponentFdvDokumenter => Set<ComponentFdvDokument>();
    public DbSet<ComponentMontasjebladDokument> ComponentMontasjebladDokumenter => Set<ComponentMontasjebladDokument>();
    public DbSet<ComponentDatabladDokument> ComponentDatabladDokumenter => Set<ComponentDatabladDokument>();
    public DbSet<PlantegningPdf> PlantegningPdfer => Set<PlantegningPdf>();
    public DbSet<PlantegningArkiv> PlantegningArkiv => Set<PlantegningArkiv>();

    // Plantegningsfilen (PlantegningFil) deler rad med plantegningen og er
    // påkrevd - EF krever at den også er lastet når en plantegning slettes
    // (direkte eller via et prosjekt som slettes). Den lastes derfor her rett
    // før lagring, slik at sletting virker uansett hvor den gjøres fra.
    private void LastFilerForSlettedePlantegninger()
    {
        foreach (var entry in ChangeTracker.Entries<Plantegning>().Where(e => e.State == EntityState.Deleted && e.Entity.Fil is null).ToList())
        {
            entry.Reference(p => p.Fil).Load();
            if (entry.Entity.Fil is not null)
            {
                Entry(entry.Entity.Fil).State = EntityState.Deleted;
            }
        }
    }

    // Nye prosjekter, tilbud og arbeidsordrer får navnet til den innloggede brukeren som
    // «Opprettet av», og arbeidsordre som markeres fakturert får «Fakturert av».
    // Skjulte eier-/supportbrukere skrives ikke inn.
    private void SettOpprettetAv()
    {
        var nye = ChangeTracker.Entries()
            .Where(e => (e.State == EntityState.Added && e.Entity is Prosjekt or PortalItlock.Web.Models.Tilbud or PortalItlock.Web.Models.Arbeidsordre)
                || (e.Entity is PortalItlock.Web.Models.Arbeidsordre { Status: ArbeidsordreStatus.Fakturert, FakturertAvBrukerId: null }
                    && (e.State == EntityState.Added || (e.State == EntityState.Modified && e.Property("Status").IsModified))))
            .ToList();
        if (nye.Count == 0 || InnloggetBrukerId is not { } brukerId)
        {
            return;
        }

        var bruker = Brukere.Local.FirstOrDefault(b => b.Id == brukerId)
            ?? Brukere.AsNoTracking().FirstOrDefault(b => b.Id == brukerId);
        if (bruker is null || bruker.ErSkjult)
        {
            return;
        }

        foreach (var e in nye)
        {
            switch (e.Entity)
            {
                case Prosjekt p when p.OpprettetAvBrukerId is null:
                    p.OpprettetAvBrukerId = bruker.Id;
                    p.OpprettetAvNavn = bruker.Navn;
                    break;
                case PortalItlock.Web.Models.Tilbud t when t.OpprettetAvBrukerId is null:
                    t.OpprettetAvBrukerId = bruker.Id;
                    t.OpprettetAvNavn = bruker.Navn;
                    break;
                case PortalItlock.Web.Models.Arbeidsordre a:
                    if (e.State == EntityState.Added && a.OpprettetAvBrukerId is null)
                    {
                        a.OpprettetAvBrukerId = bruker.Id;
                        a.OpprettetAvNavn = bruker.Navn;
                    }
                    if (a is { Status: ArbeidsordreStatus.Fakturert, FakturertAvBrukerId: null })
                    {
                        a.FakturertAvBrukerId = bruker.Id;
                        a.FakturertAvNavn = bruker.Navn;
                    }
                    break;
            }
        }
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ForkastNaarLaast();
        LastFilerForSlettedePlantegninger();
        SettOpprettetAv();
        NummererAvvik();
        NummererTilbudOgOrdre();
        SynkKodelinjer();
        var varsler = FinnVarsler();
        var komponentEndringer = FinnKomponentEndringer();
        var filer = ForberedKomponentFiler();
        int resultat;
        try
        {
            resultat = base.SaveChanges(acceptAllChangesOnSuccess);
        }
        catch
        {
            FullforKomponentFiler(filer, lagret: false);
            throw;
        }
        FullforKomponentFiler(filer, lagret: true);
        if (SkrivKomponentLogg(komponentEndringer))
        {
            try
            {
                base.SaveChanges(acceptAllChangesOnSuccess);
            }
            catch (Exception)
            {
                ForkastKomponentLogg();
            }
        }
        SendVarsler(varsler);
        return resultat;
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ForkastNaarLaast();
        LastFilerForSlettedePlantegninger();
        SettOpprettetAv();
        NummererAvvik();
        NummererTilbudOgOrdre();
        SynkKodelinjer();
        var varsler = FinnVarsler();
        var komponentEndringer = FinnKomponentEndringer();
        var filer = ForberedKomponentFiler();
        int resultat;
        try
        {
            resultat = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }
        catch
        {
            FullforKomponentFiler(filer, lagret: false);
            throw;
        }
        FullforKomponentFiler(filer, lagret: true);
        if (SkrivKomponentLogg(komponentEndringer))
        {
            try
            {
                await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
            }
            catch (Exception)
            {
                ForkastKomponentLogg();
            }
        }
        SendVarsler(varsler);
        return resultat;
    }

    // ---- Filene på varene ligger på disk (Services/KomponentFilLager) ----
    // Bilde, FDV, montasjeblad og datablad lagres som filer ved siden av
    // databasen. Ved lagring skrives fila til disk og kolonnen i databasen
    // står tom; KomponentFilerExtensions.LastFilerAsync leser dem inn igjen.
    private string? _komponentFilMappe;
    private bool _komponentFilMappeLest;

    internal string? KomponentFilMappe
    {
        get
        {
            if (!_komponentFilMappeLest)
            {
                _komponentFilMappeLest = true;
                try
                {
                    _komponentFilMappe = Database.IsSqlite() ? PortalItlock.Web.Services.KomponentFilLager.Mappe(Database.GetConnectionString()) : null;
                }
                catch (InvalidOperationException)
                {
                    _komponentFilMappe = null;
                }
            }
            return _komponentFilMappe;
        }
    }

    // Kolonne "*" = hele varen er slettet.
    private sealed record FilEndring(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry Entry, string Kolonne, byte[]? Data, string? Midlertidig, bool EtterLagring);

    private List<FilEndring> ForberedKomponentFiler()
    {
        var liste = new List<FilEndring>();
        if (KomponentFilMappe is not { } mappe)
        {
            return liste;
        }

        foreach (var e in ChangeTracker.Entries<ComponentFiler>().ToList())
        {
            if (e.State is not (EntityState.Modified or EntityState.Added))
            {
                continue;
            }

            // Ny vare: Id finnes først etter lagring, så fila skrives etterpå.
            var nyVare = e.State == EntityState.Added && e.Property(nameof(ComponentFiler.Id)).IsTemporary;
            foreach (var k in PortalItlock.Web.Services.KomponentFilLager.Kolonner)
            {
                var prop = e.Property(k);
                var data = (byte[]?)prop.CurrentValue;
                if (nyVare)
                {
                    if (data is not null)
                    {
                        liste.Add(new FilEndring(e, k, data, null, EtterLagring: true));
                    }
                    continue;
                }

                if (e.State == EntityState.Modified && !prop.IsModified)
                {
                    continue;
                }

                // Lagt til på en vare som fantes (filene var ikke lastet): bare
                // filene som er satt skrives, de andre blir liggende på disken.
                if (e.State == EntityState.Added && data is null)
                {
                    continue;
                }

                var tmp = data is null ? null : PortalItlock.Web.Services.KomponentFilLager.SkrivMidlertidig(mappe, e.Entity.Id, k, data);
                liste.Add(new FilEndring(e, k, data, tmp, EtterLagring: false));
                prop.CurrentValue = null;
            }
        }

        foreach (var e in ChangeTracker.Entries<Component>().Where(e => e.State == EntityState.Deleted))
        {
            liste.Add(new FilEndring(e, "*", null, null, false));
        }
        return liste;
    }

    private void FullforKomponentFiler(List<FilEndring> liste, bool lagret)
    {
        if (liste.Count == 0 || KomponentFilMappe is not { } mappe)
        {
            return;
        }

        foreach (var f in liste)
        {
            if (f.Kolonne == "*")
            {
                if (lagret)
                {
                    PortalItlock.Web.Services.KomponentFilLager.SlettVare(mappe, ((Component)f.Entry.Entity).Id);
                }
                continue;
            }

            var prop = f.Entry.Property(f.Kolonne);
            if (!lagret)
            {
                // Ingenting ble lagret: fila i minnet settes tilbake, så neste forsøk lagrer den.
                if (f.Midlertidig is not null)
                {
                    PortalItlock.Web.Services.KomponentFilLager.SlettStille(f.Midlertidig);
                }
                if (!f.EtterLagring)
                {
                    prop.CurrentValue = f.Data;
                }
                continue;
            }

            var id = ((ComponentFiler)f.Entry.Entity).Id;
            if (f.EtterLagring)
            {
                PortalItlock.Web.Services.KomponentFilLager.Skriv(mappe, id, f.Kolonne, f.Data!);
                Database.ExecuteSqlRaw($"UPDATE \"Components\" SET \"{f.Kolonne}\" = NULL WHERE \"Id\" = {id}");
            }
            else if (f.Midlertidig is not null)
            {
                PortalItlock.Web.Services.KomponentFilLager.Flytt(f.Midlertidig, mappe, id, f.Kolonne);
            }
            else
            {
                PortalItlock.Web.Services.KomponentFilLager.Slett(mappe, id, f.Kolonne);
            }

            // Fila er fortsatt med på varen i minnet, uten å regnes som endret.
            prop.CurrentValue = f.Data;
            prop.OriginalValue = f.Data;
            prop.IsModified = false;
        }
    }

    // ---- Komponentlogg på dører (DorKomponentLogg) ----
    private sealed record KomponentEndring(DorKomponent Komponent, string Hendelse, int Antall, string? Merknad);

    // Leses før lagring (da vet vi hva som er lagt til, fjernet og endret), men
    // skrives etter, fordi nye dører først får Id ved lagringen.
    private List<KomponentEndring> FinnKomponentEndringer()
    {
        var liste = new List<KomponentEndring>();
        var slettedeDorer = ChangeTracker.Entries<Dor>().Where(e => e.State == EntityState.Deleted).Select(e => e.Entity.Id).ToHashSet();
        foreach (var e in ChangeTracker.Entries<DorKomponent>())
        {
            var k = e.Entity;
            if (slettedeDorer.Contains(k.DorId))
            {
                continue;
            }
            switch (e.State)
            {
                case EntityState.Added:
                    liste.Add(new(k, DorKomponentHendelse.LagtTil, k.Antall, null));
                    if (k.Montert)
                    {
                        liste.Add(new(k, DorKomponentHendelse.Montert, k.Antall, null));
                    }
                    break;
                case EntityState.Deleted:
                    liste.Add(new(k, DorKomponentHendelse.Fjernet, (int)(e.Property(x => x.Antall).OriginalValue), null));
                    break;
                case EntityState.Modified:
                    if (e.Property(x => x.Montert).IsModified && k.Montert && !e.Property(x => x.Montert).OriginalValue)
                    {
                        liste.Add(new(k, DorKomponentHendelse.Montert, k.Antall, null));
                    }
                    if (e.Property(x => x.Antall).IsModified && e.Property(x => x.Antall).OriginalValue != k.Antall)
                    {
                        liste.Add(new(k, DorKomponentHendelse.AntallEndret, k.Antall, $"{e.Property(x => x.Antall).OriginalValue} → {k.Antall}"));
                    }
                    break;
            }
        }
        return liste;
    }

    // Feiler lagringen av loggen, skal ikke de ulagrede radene henge igjen og
    // stoppe neste lagring.
    private void ForkastKomponentLogg()
    {
        foreach (var e in ChangeTracker.Entries<DorKomponentLogg>().Where(e => e.State == EntityState.Added).ToList())
        {
            e.State = EntityState.Detached;
        }
    }

    private bool SkrivKomponentLogg(List<KomponentEndring> endringer)
    {
        if (endringer.Count == 0)
        {
            return false;
        }
        try
        {
            var ider = endringer.Select(x => x.Komponent.ComponentId).Distinct().ToList();
            var varer = Components.AsNoTracking().Where(c => ider.Contains(c.Id))
                .Select(c => new { c.Id, c.Navn, c.Produktkode, Type = c.Type != null ? c.Type.Navn : null })
                .ToDictionary(c => c.Id);
            foreach (var x in endringer)
            {
                varer.TryGetValue(x.Komponent.ComponentId, out var v);
                DorKomponentLogger.Add(new DorKomponentLogg
                {
                    DorId = x.Komponent.DorId,
                    ComponentId = x.Komponent.ComponentId,
                    Navn = v?.Navn ?? x.Komponent.Component?.Navn ?? $"Vare {x.Komponent.ComponentId}",
                    Produktkode = v?.Produktkode,
                    Komponenttype = v?.Type,
                    Hendelse = x.Hendelse,
                    Antall = x.Antall,
                    Tidspunkt = x.Hendelse == DorKomponentHendelse.Montert && x.Komponent.MontertDato is { } md ? md : DateTime.Now,
                    BrukerId = x.Hendelse == DorKomponentHendelse.Montert ? x.Komponent.MontertAvBrukerId ?? LoggBrukerId : LoggBrukerId,
                    Merknad = x.Merknad ?? LoggMerknad
                });
            }
            return true;
        }
        catch (Exception)
        {
            // Loggen skal aldri stoppe selve lagringen.
            return false;
        }
    }

    // Nye avvik får neste løpenummer (AVV-0001, AVV-0002 …) i organisasjonen.
    // Nye tilbud og ordre får nummer fra nummerserien. Tilbudene først, siden en ordre
    // fra et tilbud beholder tilbudets nummer.
    private void NummererTilbudOgOrdre()
    {
        if (!Database.IsSqlite())
        {
            return;
        }

        foreach (var e in ChangeTracker.Entries<Tilbud>().Where(e => e.State == EntityState.Added && e.Entity.Nummer is null).ToList())
        {
            e.Entity.Nummer = PortalItlock.Web.Services.Ordrenummer.TaNeste(this);
        }

        foreach (var e in ChangeTracker.Entries<Arbeidsordre>().Where(e => e.State == EntityState.Added && e.Entity.Nummer is null).ToList())
        {
            var fraTilbud = e.Entity.Tilbud is { } t ? t.Nummer
                : e.Entity.TilbudId is int tid ? Tilbud.AsNoTracking().Where(x => x.Id == tid).Select(x => x.Nummer).FirstOrDefault() : null;
            e.Entity.Nummer = fraTilbud is int n
                ? PortalItlock.Web.Services.Ordrenummer.ForOrdreFraTilbud(this, n)
                : PortalItlock.Web.Services.Ordrenummer.TaNeste(this).ToString();
        }
    }

    private void NummererAvvik()
    {
        var nye = ChangeTracker.Entries<Avvik>().Where(e => e.State == EntityState.Added && e.Entity.Nummer == 0).ToList();
        if (nye.Count == 0)
        {
            return;
        }

        var neste = (Avvik.Max(a => (int?)a.Nummer) ?? 0) + 1;
        foreach (var e in nye)
        {
            e.Entity.Nummer = neste++;
        }
    }

    // Tilbud med kodelinjer: montasjefeltene regnes ut fra linjene (og varenes
    // utpris for prosentkodene) hver gang tilbudet lagres med linjene lastet,
    // så summen alltid stemmer, uansett hvor endringen ble gjort.
    private void SynkKodelinjer()
    {
        foreach (var e in ChangeTracker.Entries<Tilbud>().Where(e => e.State != EntityState.Deleted && e.Entity.BrukerKodelinjer))
        {
            if (!e.Collection(t => t.KodeLinjer).IsLoaded || !e.Collection(t => t.Linjer).IsLoaded)
            {
                continue;
            }

            var utprisVarer = e.Entity.Linjer.Where(l => l.LevertAv == LevertAv.F && !l.ErGruppering).Sum(l => l.Utpris * l.Antall);
            PortalItlock.Web.Services.KodeLinjeBeregner.Synk(e.Entity, utprisVarer);
        }
    }

    // E-postvarsler: arbeidsordre som får ny ansvarlig montør, og nye
    // forespørsler. Id-ene er ikke satt før lagring, så entitetene huskes og
    // leses etterpå. Mange ordre i én lagring (import) gir ingen varsler.
    // Settes av DemodataService, så demodata aldri sender e-post eller varsler.
    public bool UtenVarsler { get; set; }

    private List<(string Nokkel, object Entitet, int? BrukerId)> FinnVarsler()
    {
        var liste = new List<(string, object, int?)>();
        if (UtenVarsler)
        {
            return liste;
        }
        foreach (var e in ChangeTracker.Entries<Arbeidsordre>())
        {
            var montor = e.Entity.AnsvarligMontorId;
            if (montor is null)
            {
                continue;
            }

            var ny = e.State == EntityState.Added
                || (e.State == EntityState.Modified && e.Property(o => o.AnsvarligMontorId).IsModified
                    && e.Property(o => o.AnsvarligMontorId).OriginalValue != montor);
            if (ny)
            {
                liste.Add((EpostVarsler.OrdreTildelt, e.Entity, montor));
            }
        }

        if (liste.Count > 10)
        {
            liste.Clear();
        }

        foreach (var e in ChangeTracker.Entries<Foresporsel>().Where(e => e.State == EntityState.Added))
        {
            liste.Add((EpostVarsler.ForesporselNy, e.Entity, null));
        }

        foreach (var e in ChangeTracker.Entries<Avvik>().Where(e => e.State == EntityState.Added))
        {
            liste.Add((EpostVarsler.AvvikNytt, e.Entity, e.Entity.OpprettetAvBrukerId));
        }

        // Prosjekt satt til Overlevert, fra Prosjektøkonomi eller fra prosjektet.
        foreach (var e in ChangeTracker.Entries<Prosjekt>())
        {
            var ny = e.Entity.Status == ProsjektStatus.Overlevert
                && (e.State == EntityState.Added
                    || (e.State == EntityState.Modified && e.Property(p => p.Status).IsModified && e.Property(p => p.Status).OriginalValue != ProsjektStatus.Overlevert));
            if (ny)
            {
                liste.Add((EpostVarsler.ProsjektOverlevert, e.Entity, null));
            }
        }

        return liste;
    }

    private void SendVarsler(List<(string Nokkel, object Entitet, int? BrukerId)> varsler)
    {
        if (varsler.Count == 0)
        {
            return;
        }

        var tilkobling = Database.GetConnectionString();
        if (string.IsNullOrWhiteSpace(tilkobling) || tilkobling.Contains(":memory:"))
        {
            return;
        }

        foreach (var (nokkel, entitet, brukerId) in varsler)
        {
            var id = entitet switch
            {
                Arbeidsordre o => o.Id,
                Foresporsel f => f.Id,
                Avvik a => a.Id,
                Prosjekt p => p.Id,
                _ => 0
            };
            if (id > 0)
            {
                PortalItlock.Web.Services.EpostVarselKo.Legg(new PortalItlock.Web.Services.EpostVarselKo.Hendelse(tilkobling, nokkel, id, brukerId));
            }
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDbFunction(typeof(ApplicationDbContext).GetMethod(nameof(InneholderUavhengigAvStorForbokstav))!)
            .HasName(SqliteUnicodeFunctionsInterceptor.FunksjonNavn);

        // Lagerstyring
        modelBuilder.Entity<LagerBevegelse>(e =>
        {
            e.HasIndex(b => new { b.ComponentId, b.LagerId });
            e.HasIndex(b => b.Tidspunkt);
            e.Property(b => b.KostPerStk).HasConversion<double>();
        });
        modelBuilder.Entity<VareLagerplass>().HasIndex(p => new { p.ComponentId, p.LagerId }).IsUnique();
        modelBuilder.Entity<DorKomponentLogg>().HasIndex(l => l.DorId);
        modelBuilder.Entity<ServicerundeDor>().HasIndex(d => d.DorId);
        modelBuilder.Entity<ServicePrisRegelVersjon>().HasIndex(v => v.Versjon).IsUnique();
        modelBuilder.Entity<ElektroTilbud>(e =>
        {
            e.HasIndex(t => t.Nummer).IsUnique();
            e.HasIndex(t => t.Token).IsUnique();
            e.HasOne(t => t.Kunde).WithMany().HasForeignKey(t => t.KundeId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(t => t.Prosjekt).WithMany().HasForeignKey(t => t.ProsjektId).OnDelete(DeleteBehavior.SetNull);
            e.HasMany(t => t.Meldinger).WithOne(m => m.Tilbud).HasForeignKey(m => m.TilbudId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<ElektroTegning>().HasOne(t => t.Tilbud).WithMany().HasForeignKey(t => t.TilbudId).OnDelete(DeleteBehavior.SetNull);
        modelBuilder.Entity<ElektroFil>().HasOne<ElektroMelding>().WithMany().HasForeignKey(f => f.MeldingId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<ElektroFil>().HasOne<ElektroTilbud>().WithMany().HasForeignKey(f => f.TilbudId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<ElektroFil>().HasOne(f => f.Tegning).WithMany().HasForeignKey(f => f.TegningId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<Lager>().HasOne(l => l.Prosjekt).WithMany().HasForeignKey(l => l.ProsjektId).OnDelete(DeleteBehavior.SetNull);
        modelBuilder.Entity<Innkjopsordre>(e =>
        {
            e.HasIndex(o => o.Nummer).IsUnique();
            e.HasIndex(o => o.Status);
            e.HasOne(o => o.Leverandor).WithMany().HasForeignKey(o => o.LeverandorId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(o => o.Prosjekt).WithMany().HasForeignKey(o => o.ProsjektId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(o => o.Lager).WithMany().HasForeignKey(o => o.LagerId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<InnkjopBilag>().HasIndex(b => b.Status);
        modelBuilder.Entity<InnkjopBilag>().HasIndex(b => b.EmailId);
        modelBuilder.Entity<LagerBevegelse>().HasIndex(b => b.InnkjopsordreId);
        // Prosjektøkonomi og etterkalkyle
        modelBuilder.Entity<TilbudBudsjett>(e =>
        {
            e.HasIndex(b => b.TilbudId).IsUnique();
            e.HasOne(b => b.Tilbud).WithMany().HasForeignKey(b => b.TilbudId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<ProsjektEtterkalkyle>(e =>
        {
            e.HasIndex(k => k.ProsjektId).IsUnique();
            e.HasOne(k => k.Prosjekt).WithMany().HasForeignKey(k => k.ProsjektId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<PrisKode>(e =>
        {
            e.HasIndex(k => k.Kode).IsUnique();
        });
        modelBuilder.Entity<TilbudKodeLinje>(e =>
        {
            e.HasIndex(l => l.TilbudId);
            e.HasOne(l => l.Tilbud).WithMany(t => t.KodeLinjer).HasForeignKey(l => l.TilbudId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<ArbeidsordreKodeLinje>(e =>
        {
            e.HasIndex(l => l.ArbeidsordreId);
            e.HasOne(l => l.Arbeidsordre).WithMany(a => a.KodeLinjer).HasForeignKey(l => l.ArbeidsordreId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<ProsjektAkonto>(e =>
        {
            e.HasIndex(a => a.ProsjektId);
            e.HasOne(a => a.Prosjekt).WithMany().HasForeignKey(a => a.ProsjektId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<ProsjektBudsjettJustering>(e =>
        {
            e.HasIndex(j => new { j.ProsjektId, j.Post }).IsUnique();
            e.HasOne(j => j.Prosjekt).WithMany().HasForeignKey(j => j.ProsjektId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<ProsjektplanAktivitet>(e =>
        {
            e.HasIndex(a => a.ProsjektId);
            e.HasOne(a => a.Prosjekt).WithMany().HasForeignKey(a => a.ProsjektId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(a => a.Oppgaver).WithOne(o => o.Aktivitet).HasForeignKey(o => o.AktivitetId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<ProsjektRolle>(e =>
        {
            e.HasIndex(r => new { r.ProsjektId, r.Rolle }).IsUnique();
            e.HasOne(r => r.Prosjekt).WithMany().HasForeignKey(r => r.ProsjektId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(r => r.Bruker).WithMany().HasForeignKey(r => r.BrukerId).OnDelete(DeleteBehavior.SetNull);
        });
        modelBuilder.Entity<AnsattTimekost>(e =>
        {
            e.HasIndex(t => t.BrukerId).IsUnique();
            e.HasOne(t => t.Bruker).WithMany().HasForeignKey(t => t.BrukerId).OnDelete(DeleteBehavior.Cascade);
            e.Ignore(t => t.Timekost);
        });
        modelBuilder.Entity<MontorKjop>(e =>
        {
            e.HasIndex(k => k.ArbeidsordreId);
            e.HasIndex(k => k.Status);
            e.Property(k => k.Pris).HasPrecision(18, 2);
            e.HasOne(k => k.Arbeidsordre).WithMany().HasForeignKey(k => k.ArbeidsordreId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(k => k.Component).WithMany().HasForeignKey(k => k.ComponentId).OnDelete(DeleteBehavior.SetNull);
        });
        modelBuilder.Entity<LagerReservasjon>(e =>
        {
            e.HasIndex(r => r.ComponentId);
            e.HasIndex(r => r.ProsjektId);
            e.HasIndex(r => r.ArbeidsordreId);
            e.HasOne(r => r.Lager).WithMany().HasForeignKey(r => r.LagerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(r => r.Prosjekt).WithMany().HasForeignKey(r => r.ProsjektId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(r => r.Arbeidsordre).WithMany().HasForeignKey(r => r.ArbeidsordreId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PackageRequirement>(entity =>
        {
            entity.HasKey(pr => new { pr.PackageId, pr.RequirementValueId });

            entity.HasOne(pr => pr.Package)
                .WithMany(p => p.Krav)
                .HasForeignKey(pr => pr.PackageId);

            entity.HasOne(pr => pr.RequirementValue)
                .WithMany(rv => rv.Pakker)
                .HasForeignKey(pr => pr.RequirementValueId);
        });

        modelBuilder.Entity<PackageComponent>(entity =>
        {
            entity.HasKey(pc => new { pc.PackageId, pc.ComponentId });

            entity.HasOne(pc => pc.Package)
                .WithMany(p => p.Komponenter)
                .HasForeignKey(pc => pc.PackageId);

            entity.HasOne(pc => pc.Component)
                .WithMany(c => c.Pakker)
                .HasForeignKey(pc => pc.ComponentId);

            entity.HasOne(pc => pc.ValgtType)
                .WithMany()
                .HasForeignKey(pc => pc.ComponentTypeId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.Navigation(pc => pc.ValgtType).AutoInclude();
        });

        modelBuilder.Entity<ComponentLeverandor>(entity =>
        {
            entity.HasKey(cl => new { cl.ComponentId, cl.LeverandorId });

            entity.HasOne(cl => cl.Component)
                .WithMany(c => c.Leverandorer)
                .HasForeignKey(cl => cl.ComponentId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(cl => cl.Leverandor)
                .WithMany(l => l.Komponenter)
                .HasForeignKey(cl => cl.LeverandorId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DorKomponent>(entity =>
        {
            entity.HasKey(dk => new { dk.DorId, dk.ComponentId });

            entity.HasOne(dk => dk.Dor)
                .WithMany(d => d.Komponenter)
                .HasForeignKey(dk => dk.DorId);

            entity.HasOne(dk => dk.Component)
                .WithMany()
                .HasForeignKey(dk => dk.ComponentId);

            entity.HasOne(dk => dk.ValgtType)
                .WithMany()
                .HasForeignKey(dk => dk.ComponentTypeId)
                .OnDelete(DeleteBehavior.SetNull);
            // Alltid med, så typen på døren er riktig overalt. Er nesten alltid tom.
            entity.Navigation(dk => dk.ValgtType).AutoInclude();

            entity.HasOne(dk => dk.MontertAvBruker)
                .WithMany(b => b.MonterteKomponenter)
                .HasForeignKey(dk => dk.MontertAvBrukerId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<Dor>().HasIndex(d => new { d.ProsjektId, d.IfcGuid });

        // Kassa: nummerserien for kontantfaktura/kreditnota skal være unik.
        modelBuilder.Entity<KasseSalg>().HasIndex(s => s.Nummer).IsUnique();
        modelBuilder.Entity<KasseSalg>().HasIndex(s => s.DagsoppgjorId);
        modelBuilder.Entity<KasseSalg>().HasOne(s => s.KrediterSalg).WithMany().HasForeignKey(s => s.KrediterSalgId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<KasseSalg>().HasOne(s => s.Dagsoppgjor).WithMany(d => d.Salg).HasForeignKey(s => s.DagsoppgjorId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<KasseSalgLinje>().HasOne(l => l.KasseSalg).WithMany(s => s.Linjer).HasForeignKey(l => l.KasseSalgId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<KasseVare>().HasOne(v => v.Component).WithMany().HasForeignKey(v => v.ComponentId).OnDelete(DeleteBehavior.SetNull);
        modelBuilder.Entity<KasseDagsoppgjor>().Ignore(d => d.TilBank);

        modelBuilder.Entity<Dor>()
            .HasMany(d => d.Funksjoner)
            .WithMany(f => f.Dorer)
            .UsingEntity(j => j.ToTable("DorDorFunksjoner"));

        modelBuilder.Entity<Package>()
            .HasMany(p => p.DorFunksjoner)
            .WithMany(f => f.Pakker)
            .UsingEntity(j => j.ToTable("PackageDorFunksjoner"));

        modelBuilder.Entity<Component>()
            .HasMany(c => c.Produktgrupper)
            .WithMany(p => p.Komponenter)
            .UsingEntity(j => j.ToTable("ComponentProduktgrupper"));

        // Table splitting: filene til varer og plantegninger ligger i samme
        // tabell/kolonner som før, men som egne entiteter slik at de bare
        // lastes med Include(... .Filer / .Fil) - se Component.Filer og
        // Plantegning.Fil. Kolonnenavnene er uendret.
        modelBuilder.HasDbFunction(typeof(SqlFn).GetMethod(nameof(SqlFn.TypeOf), [typeof(byte[])])!).HasName("typeof").IsBuiltIn();

        modelBuilder.Entity<Component>().Ignore(c => c.FdvData).Ignore(c => c.MontasjebladData)
            .Ignore(c => c.DatabladData).Ignore(c => c.BildeData);
        modelBuilder.Entity<Component>()
            .HasOne(c => c.Filer)
            .WithOne()
            .HasForeignKey<ComponentFiler>(f => f.Id);
        modelBuilder.Entity<ComponentFiler>().ToTable("Components");
        modelBuilder.Entity<Component>().ToTable("Components");

        modelBuilder.Entity<Kunde>().Ignore(k => k.BildeData);
        modelBuilder.Entity<Kunde>()
            .HasOne(k => k.Bilde)
            .WithOne()
            .HasForeignKey<KundeBilde>(b => b.Id);
        modelBuilder.Entity<KundeBilde>().ToTable("Kunder");
        modelBuilder.Entity<Kunde>().ToTable("Kunder");
        modelBuilder.Entity<Plantegning>().Ignore(p => p.Data);
        modelBuilder.Entity<Plantegning>()
            .HasOne(p => p.Fil)
            .WithOne()
            .HasForeignKey<PlantegningFil>(f => f.Id);
        modelBuilder.Entity<Plantegning>().Navigation(p => p.Fil).IsRequired();
        modelBuilder.Entity<PlantegningFil>().ToTable("Plantegninger");
        modelBuilder.Entity<Plantegning>().ToTable("Plantegninger");
        modelBuilder.Entity<PlantegningPdf>().HasKey(p => p.PlantegningId);
        modelBuilder.Entity<PlantegningPdf>()
            .HasOne<Plantegning>()
            .WithOne()
            .HasForeignKey<PlantegningPdf>(p => p.PlantegningId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<PlantegningArkiv>()
            .HasOne(a => a.Prosjekt)
            .WithMany()
            .HasForeignKey(a => a.ProsjektId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<ProsjektRevisjon>()
            .HasOne(r => r.Prosjekt)
            .WithMany()
            .HasForeignKey(r => r.ProsjektId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<ProsjektRevisjon>().HasIndex(r => new { r.ProsjektId, r.Nr }).IsUnique();
        modelBuilder.Entity<PlantegningRevisjon>()
            .HasOne(r => r.Plantegning)
            .WithMany(p => p.Revisjoner)
            .HasForeignKey(r => r.PlantegningId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<PlantegningBrann>()
            .HasOne(b => b.Plantegning)
            .WithOne()
            .HasForeignKey<PlantegningBrann>(b => b.PlantegningId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<PlantegningBrann>().HasIndex(b => b.PlantegningId).IsUnique();

        modelBuilder.Entity<TilbudBilde>()
            .HasOne(b => b.Tilbud)
            .WithOne()
            .HasForeignKey<TilbudBilde>(b => b.TilbudId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<TilbudBilde>().HasIndex(b => b.TilbudId).IsUnique();

        modelBuilder.Entity<RequirementValue>()
            .HasOne(rv => rv.Dimensjon)
            .WithMany(d => d.Verdier)
            .HasForeignKey(rv => rv.RequirementDimensionId);

        modelBuilder.Entity<Component>()
            .HasOne(c => c.Type)
            .WithMany(t => t.Komponenter)
            .HasForeignKey(c => c.ComponentTypeId)
            .IsRequired(false);

        modelBuilder.Entity<Arbeidsordre>()
            .HasOne(a => a.Prosjekt)
            .WithMany(p => p.Arbeidsordre)
            .HasForeignKey(a => a.ProsjektId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Arbeidsordre>()
            .HasOne(a => a.AnsvarligMontor)
            .WithMany(m => m.Arbeidsordre)
            .HasForeignKey(a => a.AnsvarligMontorId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Arbeidsordre>()
            .HasOne(a => a.Tilbud)
            .WithMany()
            .HasForeignKey(a => a.TilbudId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<ArbeidsordreMontor>(e =>
        {
            e.HasIndex(x => new { x.ArbeidsordreId, x.BrukerId }).IsUnique();
            e.HasIndex(x => x.BrukerId);
            e.HasOne(x => x.Arbeidsordre).WithMany(a => a.Montorer).HasForeignKey(x => x.ArbeidsordreId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Bruker).WithMany().HasForeignKey(x => x.BrukerId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<OrdreKreditering>().HasOne(k => k.Arbeidsordre).WithMany(a => a.Krediteringer)
            .HasForeignKey(k => k.ArbeidsordreId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<OrdreKrediteringLinje>().HasOne(l => l.OrdreKreditering).WithMany(k => k.Linjer)
            .HasForeignKey(l => l.OrdreKrediteringId).OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<ArbeidsordreTilbud>(e =>
        {
            e.HasIndex(x => new { x.ArbeidsordreId, x.TilbudId }).IsUnique();
            e.HasIndex(x => x.TilbudId);
            e.HasOne(x => x.Arbeidsordre).WithMany(a => a.EkstraTilbud).HasForeignKey(x => x.ArbeidsordreId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Tilbud).WithMany().HasForeignKey(x => x.TilbudId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Arbeidsordre>()
            .HasOne(a => a.Kunde)
            .WithMany()
            .HasForeignKey(a => a.KundeId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Arbeidsordre>()
            .HasOne(a => a.FullfortAvBruker)
            .WithMany()
            .HasForeignKey(a => a.FullfortAvBrukerId)
            .OnDelete(DeleteBehavior.SetNull);

        // Lenken kunden får for å godkjenne låsplanen slås opp på token.
        modelBuilder.Entity<Prosjekt>()
            .HasIndex(p => p.LasplanToken)
            .IsUnique();

        modelBuilder.Entity<Prosjekt>()
            .HasOne(p => p.Kunde)
            .WithMany(k => k.Prosjekter)
            .HasForeignKey(p => p.KundeId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Dor>()
            .HasOne(d => d.DorIdMal)
            .WithMany(m => m.Dorer)
            .HasForeignKey(d => d.DorIdMalId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<DorIdMal>()
            .HasOne(m => m.Prosjekt)
            .WithMany(p => p.DorIdMaler)
            .HasForeignKey(m => m.ProsjektId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Prosjekt>()
            .HasMany(p => p.Medlemmer)
            .WithMany(b => b.Prosjekter)
            .UsingEntity(j => j.ToTable("ProsjektMedlemmer"));

        modelBuilder.Entity<Timeregistrering>()
            .HasOne(t => t.Arbeidsordre)
            .WithMany(a => a.Timeregistreringer)
            .HasForeignKey(t => t.ArbeidsordreId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Timeregistrering>()
            .HasOne(t => t.Montor)
            .WithMany(m => m.Timeregistreringer)
            .HasForeignKey(t => t.MontorId)
            .OnDelete(DeleteBehavior.Restrict);

        // Ressursplan (timer per uke): raden går bort med prosjektet, timene og
        // endringene med raden. Ansvarlig nulles hvis brukeren slettes.
        modelBuilder.Entity<UkeplanRad>()
            .HasOne(r => r.Prosjekt)
            .WithMany()
            .HasForeignKey(r => r.ProsjektId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<UkeplanRad>()
            .HasOne(r => r.Ansvarlig)
            .WithMany()
            .HasForeignKey(r => r.AnsvarligId)
            .OnDelete(DeleteBehavior.SetNull);
        modelBuilder.Entity<UkeplanRad>().HasIndex(r => r.ProsjektId);
        modelBuilder.Entity<UkeplanTimer>()
            .HasOne(t => t.Rad)
            .WithMany(r => r.Timer)
            .HasForeignKey(t => t.RadId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<UkeplanTimer>().HasIndex(t => new { t.RadId, t.Ar, t.Uke }).IsUnique();
        modelBuilder.Entity<UkeplanTimer>().Property(t => t.Timer).HasPrecision(10, 2);
        modelBuilder.Entity<UkeplanKapasitet>().HasIndex(k => new { k.Ar, k.Uke }).IsUnique();
        modelBuilder.Entity<UkeplanKapasitet>().Property(k => k.Timer).HasPrecision(10, 2);
        modelBuilder.Entity<UkeplanEndring>()
            .HasOne(e => e.Rad)
            .WithMany()
            .HasForeignKey(e => e.RadId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Ressursplan>()
            .HasOne(r => r.Montor)
            .WithMany()
            .HasForeignKey(r => r.MontorId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<Ressursplan>()
            .HasOne(r => r.Arbeidsordre)
            .WithMany()
            .HasForeignKey(r => r.ArbeidsordreId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Ressursplan>()
            .HasOne(r => r.OpprettetAvBruker)
            .WithMany()
            .HasForeignKey(r => r.OpprettetAvBrukerId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Timeregistrering>()
            .HasOne(t => t.BehandletAvBruker)
            .WithMany()
            .HasForeignKey(t => t.BehandletAvBrukerId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<PlukklisteLinje>()
            .HasIndex(p => new { p.ProsjektId, p.ComponentId })
            .IsUnique();

        modelBuilder.Entity<KunngjoringPamelding>()
            .HasIndex(p => new { p.KunngjoringId, p.BrukerId })
            .IsUnique();

        modelBuilder.Entity<KunngjoringLike>()
            .HasIndex(l => new { l.KunngjoringId, l.BrukerId })
            .IsUnique();

        // Fellesskap: sletting av et fellesskap flytter innleggene tilbake til
        // standardfellesskapet (FellesskapId null fylles ut ved neste lasting).
        modelBuilder.Entity<Kunngjoring>()
            .HasOne(k => k.Fellesskap)
            .WithMany(f => f.Innlegg)
            .HasForeignKey(k => k.FellesskapId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Kunngjoring>()
            .HasOne(k => k.RosTilBruker)
            .WithMany()
            .HasForeignKey(k => k.RosTilBrukerId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<FellesskapMedlem>()
            .HasIndex(m => new { m.FellesskapId, m.BrukerId })
            .IsUnique();

        modelBuilder.Entity<KunngjoringBekreftelse>()
            .HasIndex(b => new { b.KunngjoringId, b.BrukerId })
            .IsUnique();

        modelBuilder.Entity<KunngjoringVisning>()
            .HasIndex(v => new { v.KunngjoringId, v.BrukerId })
            .IsUnique();

        modelBuilder.Entity<AvstemningStemme>()
            .HasIndex(s => new { s.KunngjoringId, s.BrukerId })
            .IsUnique();

        modelBuilder.Entity<NokkelSylinder>(entity =>
        {
            entity.HasKey(ns => new { ns.NokkelId, ns.DorId, ns.ComponentId });

            entity.HasOne(ns => ns.Nokkel)
                .WithMany()
                .HasForeignKey(ns => ns.NokkelId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<LasplanReserve>()
            .HasOne(r => r.Prosjekt)
            .WithMany()
            .HasForeignKey(r => r.ProsjektId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<NokkelLasplanReserve>(entity =>
        {
            entity.HasKey(nr => new { nr.NokkelId, nr.LasplanReserveId });

            entity.HasOne(nr => nr.Nokkel)
                .WithMany()
                .HasForeignKey(nr => nr.NokkelId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(nr => nr.LasplanReserve)
                .WithMany()
                .HasForeignKey(nr => nr.LasplanReserveId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Bruker>()
            .HasQueryFilter(b => InnloggetBrukerId == null || !b.ErSkjult || b.Id == InnloggetBrukerId);

        modelBuilder.Entity<BrukerBilde>(b =>
        {
            b.HasKey(x => x.BrukerId);
            b.HasOne(x => x.Bruker).WithOne().HasForeignKey<BrukerBilde>(x => x.BrukerId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Bruker>()
            .HasOne(b => b.Kunde)
            .WithMany()
            .HasForeignKey(b => b.KundeId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Servicehenvendelse>()
            .HasOne(s => s.Kunde)
            .WithMany()
            .HasForeignKey(s => s.KundeId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<ServicehenvendelseBilde>()
            .HasOne(b => b.Servicehenvendelse)
            .WithMany(s => s.Bilder)
            .HasForeignKey(b => b.ServicehenvendelseId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Tilvalg>()
            .HasOne(t => t.Prosjekt)
            .WithMany()
            .HasForeignKey(t => t.ProsjektId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<TilvalgAlternativ>()
            .HasOne(a => a.Tilvalg)
            .WithMany(t => t.Alternativer)
            .HasForeignKey(a => a.TilvalgId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<TilvalgMalAlternativ>()
            .HasOne(a => a.TilvalgMal)
            .WithMany(t => t.Alternativer)
            .HasForeignKey(a => a.TilvalgMalId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<SjekklistePunkt>()
            .HasOne(p => p.SjekklisteMal)
            .WithMany(m => m.Punkter)
            .HasForeignKey(p => p.SjekklisteMalId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<ArbeidsordreSjekkpunkt>()
            .HasOne(p => p.Arbeidsordre)
            .WithMany(a => a.Sjekkpunkter)
            .HasForeignKey(p => p.ArbeidsordreId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<ArbeidsordreSjekkpunkt>()
            .HasOne(p => p.FullfortAvBruker)
            .WithMany()
            .HasForeignKey(p => p.FullfortAvBrukerId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Dor>()
            .HasOne(d => d.MontertAvBruker)
            .WithMany()
            .HasForeignKey(d => d.MontertAvBrukerId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Dor>()
            .HasOne(d => d.OppdatertAvBruker)
            .WithMany()
            .HasForeignKey(d => d.OppdatertAvBrukerId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Component>()
            .HasOne(c => c.Rabattgruppe)
            .WithMany(r => r.Komponenter)
            .HasForeignKey(c => c.RabattgruppeId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<PrisHistorikk>()
            .HasOne(p => p.Component)
            .WithMany()
            .HasForeignKey(p => p.ComponentId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<ComponentFdvDokument>()
            .HasOne(d => d.Component)
            .WithMany(c => c.FdvDokumenter)
            .HasForeignKey(d => d.ComponentId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<ComponentMontasjebladDokument>()
            .HasOne(d => d.Component)
            .WithMany(c => c.MontasjebladDokumenter)
            .HasForeignKey(d => d.ComponentId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<ComponentDatabladDokument>()
            .HasOne(d => d.Component)
            .WithMany(c => c.DatabladDokumenter)
            .HasForeignKey(d => d.ComponentId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Avvik>()
            .HasOne(a => a.Dor)
            .WithMany()
            .HasForeignKey(a => a.DorId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Avvik>()
            .HasOne(a => a.OpprettetAvBruker)
            .WithMany()
            .HasForeignKey(a => a.OpprettetAvBrukerId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Avvik>()
            .HasOne(a => a.AnsvarligBruker)
            .WithMany()
            .HasForeignKey(a => a.AnsvarligBrukerId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Avvik>()
            .HasOne(a => a.Arbeidsordre)
            .WithMany()
            .HasForeignKey(a => a.ArbeidsordreId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<AvvikMedia>()
            .HasOne(m => m.Avvik)
            .WithMany(a => a.Media)
            .HasForeignKey(m => m.AvvikId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<AvvikKommentar>()
            .HasOne(k => k.Avvik)
            .WithMany(a => a.Kommentarer)
            .HasForeignKey(k => k.AvvikId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<AvvikKommentar>()
            .HasOne(k => k.Bruker)
            .WithMany()
            .HasForeignKey(k => k.BrukerId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<DorMedia>()
            .HasOne(m => m.Dor)
            .WithMany()
            .HasForeignKey(m => m.DorId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Driftsmelding>()
            .HasOne(d => d.Dor)
            .WithMany()
            .HasForeignKey(d => d.DorId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Driftsmelding>()
            .HasOne(d => d.InnmeldtAvBruker)
            .WithMany()
            .HasForeignKey(d => d.InnmeldtAvBrukerId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<DriftsmeldingMedia>()
            .HasOne(m => m.Driftsmelding)
            .WithMany(d => d.Media)
            .HasForeignKey(m => m.DriftsmeldingId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<PlanUtstyr>()
            .HasOne(p => p.Plantegning)
            .WithMany()
            .HasForeignKey(p => p.PlantegningId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<PlanForbindelse>()
            .HasOne(f => f.FraUtstyr)
            .WithMany()
            .HasForeignKey(f => f.FraUtstyrId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<PlanForbindelse>()
            .HasOne(f => f.TilUtstyr)
            .WithMany()
            .HasForeignKey(f => f.TilUtstyrId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<ServiceSjekkliste>()
            .HasMany(l => l.Punkter)
            .WithOne(p => p.ServiceSjekkliste)
            .HasForeignKey(p => p.ServiceSjekklisteId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Servicerunde>()
            .HasOne(s => s.Prosjekt)
            .WithMany()
            .HasForeignKey(s => s.ProsjektId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Servicerunde>()
            .HasOne(s => s.UtfortAvBruker)
            .WithMany()
            .HasForeignKey(s => s.UtfortAvBrukerId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<ServicerundeDel>()
            .HasOne(d => d.Servicerunde)
            .WithMany(s => s.Deler)
            .HasForeignKey(d => d.ServicerundeId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<ServicerundeDel>()
            .HasOne(d => d.Dor)
            .WithMany()
            .HasForeignKey(d => d.DorId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<ServicerundeSjekkpunkt>()
            .HasOne(p => p.Servicerunde)
            .WithMany(s => s.Sjekkpunkter)
            .HasForeignKey(p => p.ServicerundeId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<ServicerundeSjekkpunkt>()
            .HasOne(p => p.FullfortAvBruker)
            .WithMany()
            .HasForeignKey(p => p.FullfortAvBrukerId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<ServicerundeMedia>()
            .HasOne(m => m.Servicerunde)
            .WithMany(s => s.Media)
            .HasForeignKey(m => m.ServicerundeId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<ArbeidsordreMedia>()
            .HasOne(m => m.Arbeidsordre)
            .WithMany(a => a.Media)
            .HasForeignKey(m => m.ArbeidsordreId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<ArbeidsordreHylle>(e =>
        {
            e.HasOne(h => h.Arbeidsordre).WithMany().HasForeignKey(h => h.ArbeidsordreId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(h => new { h.ArbeidsordreId, h.ComponentId });
            e.Property(h => h.Hylle).HasMaxLength(40);
        });

        modelBuilder.Entity<ArbeidsordreVare>()
            .HasOne(v => v.Arbeidsordre)
            .WithMany(a => a.Varer)
            .HasForeignKey(v => v.ArbeidsordreId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<ArbeidsordreVare>()
            .HasOne(v => v.Component)
            .WithMany()
            .HasForeignKey(v => v.ComponentId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<ArbeidsordreVare>()
            .HasOne(v => v.LagtTilAvBruker)
            .WithMany()
            .HasForeignKey(v => v.LagtTilAvBrukerId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<BrukerPasswordResetToken>()
            .HasOne(t => t.Bruker)
            .WithMany()
            .HasForeignKey(t => t.BrukerId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<BrukerPasswordResetToken>()
            .HasIndex(t => t.Token)
            .IsUnique();

        modelBuilder.Entity<BefaringPdf>()
            .HasOne(p => p.Befaring)
            .WithMany()
            .HasForeignKey(p => p.BefaringId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<SjekklistePdf>()
            .HasOne(p => p.Arbeidsordre)
            .WithMany()
            .HasForeignKey(p => p.ArbeidsordreId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<KundeOppfolgingNotat>()
            .HasOne(n => n.Kunde)
            .WithMany(k => k.OppfolgingNotater)
            .HasForeignKey(n => n.KundeId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<KundeOppfolgingNotat>()
            .HasOne(n => n.OpprettetAvBruker)
            .WithMany()
            .HasForeignKey(n => n.OpprettetAvBrukerId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<KundeOppfolging>()
            .HasOne(o => o.Kunde)
            .WithMany()
            .HasForeignKey(o => o.KundeId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<KundeOppfolging>()
            .HasOne(o => o.AnsvarligBruker)
            .WithMany()
            .HasForeignKey(o => o.AnsvarligBrukerId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<KundeOppfolging>()
            .HasOne(o => o.UtfortAvBruker)
            .WithMany()
            .HasForeignKey(o => o.UtfortAvBrukerId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<KundeOppfolging>()
            .HasIndex(o => new { o.KundeId, o.Utfort, o.Frist });

        modelBuilder.Entity<Foresporsel>()
            .HasOne(f => f.AnsvarligBruker)
            .WithMany()
            .HasForeignKey(f => f.AnsvarligBrukerId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Foresporsel>()
            .HasOne(f => f.Kunde)
            .WithMany()
            .HasForeignKey(f => f.KundeId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<ForesporselMedia>().HasOne(m => m.Notat).WithMany().HasForeignKey(m => m.NotatId).OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<ForesporselNotat>()
            .HasOne(n => n.Foresporsel)
            .WithMany(f => f.Notater)
            .HasForeignKey(n => n.ForesporselId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<ForesporselNotat>()
            .HasOne(n => n.OpprettetAvBruker)
            .WithMany()
            .HasForeignKey(n => n.OpprettetAvBrukerId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<ToDoOppgave>()
            .HasOne(o => o.Bruker)
            .WithMany()
            .HasForeignKey(o => o.BrukerId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Notat>()
            .HasOne(n => n.Bruker)
            .WithMany()
            .HasForeignKey(n => n.BrukerId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<PlanlagtPrisendring>()
            .HasOne(p => p.Component)
            .WithMany()
            .HasForeignKey(p => p.ComponentId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Importhistorikk>()
            .HasOne(i => i.OpprettetAvBruker)
            .WithMany()
            .HasForeignKey(i => i.OpprettetAvBrukerId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Importhistorikk>()
            .HasOne(i => i.OpprinneligImport)
            .WithMany()
            .HasForeignKey(i => i.OpprinneligImportId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<FravarSoknad>()
            .HasOne(f => f.Bruker)
            .WithMany()
            .HasForeignKey(f => f.BrukerId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<FravarSoknad>()
            .HasOne(f => f.BehandletAvBruker)
            .WithMany()
            .HasForeignKey(f => f.BehandletAvBrukerId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<FravarSoknad>()
            .HasOne(f => f.TilOppfolgingHosBruker)
            .WithMany()
            .HasForeignKey(f => f.TilOppfolgingHosBrukerId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Tilbud>()
            .HasOne(t => t.Kunde)
            .WithMany()
            .HasForeignKey(t => t.KundeId)
            .OnDelete(DeleteBehavior.SetNull);
        // Kunden følger alltid med, så ingen steder viser prosjektets kunde ved en feil.
        modelBuilder.Entity<Tilbud>().Navigation(t => t.Kunde).AutoInclude();

        modelBuilder.Entity<ProsjektTilbudKunde>(e =>
        {
            e.HasOne(x => x.Prosjekt).WithMany().HasForeignKey(x => x.ProsjektId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Kunde).WithMany().HasForeignKey(x => x.KundeId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.ProsjektId, x.KundeId }).IsUnique();
        });

        modelBuilder.Entity<Tilbud>()
            .HasOne(t => t.OpprinneligTilbud)
            .WithMany()
            .HasForeignKey(t => t.OpprinneligTilbudId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<KoblingsSymbol>()
            .HasOne(s => s.KoblingsSkjema)
            .WithMany(k => k.Symboler)
            .HasForeignKey(s => s.KoblingsSkjemaId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<KoblingsStrek>()
            .HasOne(s => s.KoblingsSkjema)
            .WithMany(k => k.Streker)
            .HasForeignKey(s => s.KoblingsSkjemaId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<KoblingsSkjemaKomponent>()
            .HasOne(k => k.KoblingsSkjema)
            .WithMany(s => s.Komponenter)
            .HasForeignKey(k => k.KoblingsSkjemaId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<KoblingsSymbol>()
            .HasOne(s => s.SymbolBibliotek)
            .WithMany()
            .HasForeignKey(s => s.SymbolBibliotekId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<KoblingsSkjema>()
            .HasOne(k => k.Prosjekt)
            .WithMany()
            .HasForeignKey(k => k.ProsjektId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<KoblingsSkjema>()
            .HasOne(k => k.Dor)
            .WithMany()
            .HasForeignKey(k => k.DorId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<KoblingsSkjema>()
            .HasOne(k => k.Kategori)
            .WithMany(k => k.Skjemaer)
            .HasForeignKey(k => k.KategoriId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<LagretPdf>()
            .HasIndex(p => new { p.EntityType, p.EntityId });

        modelBuilder.Entity<CeGodkjenning>()
            .HasOne(c => c.Dor)
            .WithMany()
            .HasForeignKey(c => c.DorId)
            .OnDelete(DeleteBehavior.Cascade);

        // Koden i QR-en på CE-merket må være unik (statussiden slår opp på den).
        modelBuilder.Entity<CeGodkjenning>()
            .HasIndex(c => c.MerkeToken)
            .IsUnique();

        modelBuilder.Entity<CeGodkjenning>()
            .HasOne(c => c.OpprettetAvBruker)
            .WithMany()
            .HasForeignKey(c => c.OpprettetAvBrukerId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Prosjekt>()
            .HasOne(p => p.Prosjektleder)
            .WithMany()
            .HasForeignKey(p => p.ProsjektlederId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Prosjekt>()
            .HasOne(p => p.AnsvarligMontor)
            .WithMany()
            .HasForeignKey(p => p.AnsvarligMontorId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<CeGodkjenningMedia>()
            .HasOne(m => m.CeGodkjenning)
            .WithMany(c => c.Media)
            .HasForeignKey(m => m.CeGodkjenningId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Ticket>()
            .HasOne(t => t.Kunde)
            .WithMany()
            .HasForeignKey(t => t.KundeId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Ticket>()
            .HasOne(t => t.Prosjekt)
            .WithMany()
            .HasForeignKey(t => t.ProsjektId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Ticket>()
            .HasOne(t => t.Arbeidsordre)
            .WithMany()
            .HasForeignKey(t => t.ArbeidsordreId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Ticket>()
            .HasOne(t => t.AnsvarligBruker)
            .WithMany()
            .HasForeignKey(t => t.AnsvarligBrukerId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Ticket>()
            .HasOne(t => t.GodkjentAvBruker)
            .WithMany()
            .HasForeignKey(t => t.GodkjentAvBrukerId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Ticket>()
            .HasOne(t => t.Foresporsel)
            .WithMany()
            .HasForeignKey(t => t.ForesporselId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Ticket>()
            .HasOne(t => t.Servicehenvendelse)
            .WithMany()
            .HasForeignKey(t => t.ServicehenvendelseId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Ticket>()
            .HasOne(t => t.Driftsmelding)
            .WithMany()
            .HasForeignKey(t => t.DriftsmeldingId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Ticket>()
            .HasOne(t => t.Dor)
            .WithMany()
            .HasForeignKey(t => t.DorId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<TicketHendelse>()
            .HasOne(h => h.UtfortAvBruker)
            .WithMany()
            .HasForeignKey(h => h.UtfortAvBrukerId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<TilbudUtsending>().HasOne(u => u.Tilbud).WithMany().HasForeignKey(u => u.TilbudId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<TilbudUtsending>().HasIndex(u => u.Token).IsUnique();
        modelBuilder.Entity<TilbudMeldingFil>().HasOne(f => f.TilbudMelding).WithMany().HasForeignKey(f => f.TilbudMeldingId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<TilbudMelding>().HasOne(m => m.Tilbud).WithMany().HasForeignKey(m => m.TilbudId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<TilbudMelding>().HasOne(m => m.Foresporsel).WithMany().HasForeignKey(m => m.ForesporselId).OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<TilbudHendelse>()
            .HasOne(h => h.Tilbud)
            .WithMany(t => t.Hendelser)
            .HasForeignKey(h => h.TilbudId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<TilbudHendelse>()
            .HasOne(h => h.UtfortAvBruker)
            .WithMany()
            .HasForeignKey(h => h.UtfortAvBrukerId)
            .OnDelete(DeleteBehavior.SetNull);

        SeedReferenceData(modelBuilder);
    }

    // Kravdimensjoner, kravverdier og komponenttyper hentet fra itlocks egen
    // "Beslagspakker Funksjoner Dørpakker flytskjema.xlsx" (Tabell1) - dette er
    // den reelle kravmodellen og komponentlisten firmaet faktisk bruker.
    private static void SeedReferenceData(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<RequirementDimension>().HasData(
            new RequirementDimension { Id = 1, Navn = "Type dør", Rekkefolge = 1 },
            new RequirementDimension { Id = 2, Navn = "Hvilke bruk", Rekkefolge = 2 },
            new RequirementDimension { Id = 3, Navn = "FG", Rekkefolge = 3 },
            new RequirementDimension { Id = 4, Navn = "Risikoklasse", Rekkefolge = 4 },
            new RequirementDimension { Id = 5, Navn = "Lukkefunksjon", Rekkefolge = 5 },
            new RequirementDimension { Id = 6, Navn = "Antall fløyer", Rekkefolge = 6 },
            new RequirementDimension { Id = 7, Navn = "Type beslag", Rekkefolge = 7 },
            new RequirementDimension { Id = 8, Navn = "Tilbakerømning", Rekkefolge = 8 },
            new RequirementDimension { Id = 9, Navn = "Postsonesylinder", Rekkefolge = 9 }
        );

        modelBuilder.Entity<RequirementValue>().HasData(
            new RequirementValue { Id = 1, RequirementDimensionId = 1, Verdi = "Innerdør", Rekkefolge = 1 },
            new RequirementValue { Id = 2, RequirementDimensionId = 1, Verdi = "Ytterdør", Rekkefolge = 2 },

            new RequirementValue { Id = 3, RequirementDimensionId = 2, Verdi = "Låsbar", Rekkefolge = 1 },
            new RequirementValue { Id = 4, RequirementDimensionId = 2, Verdi = "Ikke låsbar", Rekkefolge = 2 },
            new RequirementValue { Id = 5, RequirementDimensionId = 2, Verdi = "Toalett", Rekkefolge = 3 },
            new RequirementValue { Id = 6, RequirementDimensionId = 2, Verdi = "Forberedt for kortleser", Rekkefolge = 4 },
            new RequirementValue { Id = 7, RequirementDimensionId = 2, Verdi = "Med kortleser", Rekkefolge = 5 },
            new RequirementValue { Id = 8, RequirementDimensionId = 2, Verdi = "Med dørbladmontert kortleser", Rekkefolge = 6 },
            new RequirementValue { Id = 9, RequirementDimensionId = 2, Verdi = "Kun rømning RK 1-4", Rekkefolge = 7 },
            new RequirementValue { Id = 10, RequirementDimensionId = 2, Verdi = "Kun rømning RK 1-6", Rekkefolge = 8 },

            new RequirementValue { Id = 11, RequirementDimensionId = 3, Verdi = "Ikke FG", Rekkefolge = 1 },
            new RequirementValue { Id = 12, RequirementDimensionId = 3, Verdi = "FG", Rekkefolge = 2 },

            new RequirementValue { Id = 13, RequirementDimensionId = 4, Verdi = "Ikke rømning", Rekkefolge = 1 },
            new RequirementValue { Id = 14, RequirementDimensionId = 4, Verdi = "1-4", Rekkefolge = 2 },
            new RequirementValue { Id = 15, RequirementDimensionId = 4, Verdi = "1-6", Rekkefolge = 3 },

            new RequirementValue { Id = 16, RequirementDimensionId = 5, Verdi = "Ingen lukker", Rekkefolge = 1 },
            new RequirementValue { Id = 17, RequirementDimensionId = 5, Verdi = "Dørlukker", Rekkefolge = 2 },
            new RequirementValue { Id = 18, RequirementDimensionId = 5, Verdi = "Automatikk", Rekkefolge = 3 },
            new RequirementValue { Id = 19, RequirementDimensionId = 5, Verdi = "Dørlukker/automatikk", Rekkefolge = 4 },

            new RequirementValue { Id = 20, RequirementDimensionId = 6, Verdi = "1-fløyet", Rekkefolge = 1 },
            new RequirementValue { Id = 21, RequirementDimensionId = 6, Verdi = "2-fløyet", Rekkefolge = 2 },
            new RequirementValue { Id = 22, RequirementDimensionId = 6, Verdi = "Skyvedør", Rekkefolge = 3 },
            new RequirementValue { Id = 32, RequirementDimensionId = 6, Verdi = "Automatisk skyvedør", Rekkefolge = 4 },

            new RequirementValue { Id = 23, RequirementDimensionId = 7, Verdi = "Mekanisk", Rekkefolge = 1 },
            new RequirementValue { Id = 24, RequirementDimensionId = 7, Verdi = "Elektrisk", Rekkefolge = 2 },
            new RequirementValue { Id = 25, RequirementDimensionId = 7, Verdi = "Lukket/låst signal", Rekkefolge = 3 },
            new RequirementValue { Id = 26, RequirementDimensionId = 7, Verdi = "Hengelås", Rekkefolge = 4 },

            new RequirementValue { Id = 27, RequirementDimensionId = 8, Verdi = "Nei", Rekkefolge = 1 },
            new RequirementValue { Id = 28, RequirementDimensionId = 8, Verdi = "Ja", Rekkefolge = 2 },
            new RequirementValue { Id = 29, RequirementDimensionId = 8, Verdi = "Ikke aktuelt", Rekkefolge = 3 },

            new RequirementValue { Id = 30, RequirementDimensionId = 9, Verdi = "Nei", Rekkefolge = 1 },
            new RequirementValue { Id = 31, RequirementDimensionId = 9, Verdi = "Ja", Rekkefolge = 2 }
        );

        modelBuilder.Entity<ComponentType>().HasData(
            new ComponentType { Id = 1, Navn = "Låskasse 1" },
            new ComponentType { Id = 2, Navn = "Sluttstykke 1" },
            new ComponentType { Id = 3, Navn = "Stolpe 1" },
            new ComponentType { Id = 4, Navn = "Sylinder 1 utv" },
            new ComponentType { Id = 5, Navn = "Sylinder 1 innv." },
            new ComponentType { Id = 6, Navn = "Sylinder utstyr" },
            new ComponentType { Id = 7, Navn = "Sylinder utstyr 2" },
            new ComponentType { Id = 8, Navn = "Sylinder utstyr 3" },
            new ComponentType { Id = 9, Navn = "Håndtak" },
            new ComponentType { Id = 10, Navn = "Dørvrider" },
            new ComponentType { Id = 11, Navn = "Skilt 1" },
            new ComponentType { Id = 12, Navn = "Låskasse 2" },
            new ComponentType { Id = 13, Navn = "Sluttstykke 2" },
            new ComponentType { Id = 14, Navn = "Sluttstykke 2 utstyr" },
            new ComponentType { Id = 15, Navn = "Sylinder 2 utv" },
            new ComponentType { Id = 16, Navn = "Sylinder 2 innv" },
            new ComponentType { Id = 17, Navn = "Sylinder 2 utstyr" },
            new ComponentType { Id = 18, Navn = "Sylinder 2 utstyr 2" },
            new ComponentType { Id = 19, Navn = "Skilt 2" },
            new ComponentType { Id = 20, Navn = "Sylinderskruer" },
            new ComponentType { Id = 21, Navn = "Dørautomatikk" },
            new ComponentType { Id = 22, Navn = "Dørautomatikk arm/skinne" },
            new ComponentType { Id = 23, Navn = "Klemsikring bakkant" },
            new ComponentType { Id = 24, Navn = "Klemsikring forkant" },
            new ComponentType { Id = 25, Navn = "Kelmsikring karmoverføring" },
            new ComponentType { Id = 26, Navn = "Dørautomatikk utstyr" },
            new ComponentType { Id = 27, Navn = "Dørautomatikk utstyr 2" },
            new ComponentType { Id = 28, Navn = "Dørautomatikk blindplugg" },
            new ComponentType { Id = 29, Navn = "Dørautomatikk utstyr 4" },
            new ComponentType { Id = 30, Navn = "Dørautomatikk utstyr 5" },
            new ComponentType { Id = 31, Navn = "Kortleser inn" },
            new ComponentType { Id = 32, Navn = "Kortleser ut" },
            new ComponentType { Id = 33, Navn = "Kortleser styreenhet" },
            new ComponentType { Id = 34, Navn = "Impulsbryter innv" },
            new ComponentType { Id = 35, Navn = "Impulsbryter utv." },
            new ComponentType { Id = 36, Navn = "Impulsbryter utstyr" },
            new ComponentType { Id = 37, Navn = "Nøkkelbryter" },
            new ComponentType { Id = 38, Navn = "Nkl.bryter sylinder" },
            new ComponentType { Id = 39, Navn = "Dørlukker aktiv fløy" },
            new ComponentType { Id = 40, Navn = "Dørlukker arm/skinne" },
            new ComponentType { Id = 41, Navn = "Dørlukker passiv fløy" },
            new ComponentType { Id = 42, Navn = "Dørlukker utstyr" },
            new ComponentType { Id = 43, Navn = "Dørlukker utstyr 2" },
            new ComponentType { Id = 44, Navn = "Panikkbeslag/Skåte" },
            new ComponentType { Id = 45, Navn = "Panikkbeslag utstyr" },
            new ComponentType { Id = 46, Navn = "Panikkbeslag utstyr 2" },
            new ComponentType { Id = 47, Navn = "Panikkbeslag utstyr 3" },
            new ComponentType { Id = 48, Navn = "Panikkbeslag utstyr 4" },
            new ComponentType { Id = 49, Navn = "Panikkbeslag utstyr 5" },
            new ComponentType { Id = 50, Navn = "Magnetlås passiv fløy" },
            new ComponentType { Id = 51, Navn = "Magnetlås utstyr" },
            new ComponentType { Id = 52, Navn = "Magnetlås utstyr 2" },
            new ComponentType { Id = 53, Navn = "Nødutstyr mekanisk" },
            new ComponentType { Id = 54, Navn = "Nødutstyr elektrisk" },
            new ComponentType { Id = 55, Navn = "Karmoverføring aktiv fløy" },
            new ComponentType { Id = 56, Navn = "Karmoverføring passiv fløy" },
            new ComponentType { Id = 57, Navn = "Kabel" },
            new ComponentType { Id = 58, Navn = "Dørstopper" },
            new ComponentType { Id = 59, Navn = "Magnetkontakt" },
            new ComponentType { Id = 60, Navn = "Grensesnittboks" },
            new ComponentType { Id = 61, Navn = "Grensesnittboks utstyr 1" },
            new ComponentType { Id = 62, Navn = "Grensesnittboks utstyr 2" },
            new ComponentType { Id = 63, Navn = "Diverse 1" },
            new ComponentType { Id = 64, Navn = "Diverse 2" },
            new ComponentType { Id = 65, Navn = "Diverse 3" }
        );

        modelBuilder.Entity<DoorEnvironmentDocument>().HasData(
            new DoorEnvironmentDocument { Id = 1, Navn = "Dørmiljø 1", FileName = "dormiljo-1.pdf", Rekkefolge = 1 },
            new DoorEnvironmentDocument { Id = 2, Navn = "Dørmiljø 2", FileName = "dormiljo-2.pdf", Rekkefolge = 2 },
            new DoorEnvironmentDocument { Id = 3, Navn = "Dørmiljø 3", FileName = "dormiljo-3.pdf", Rekkefolge = 3 },
            new DoorEnvironmentDocument { Id = 4, Navn = "Dørmiljø 4", FileName = "dormiljo-4.pdf", Rekkefolge = 4 },
            new DoorEnvironmentDocument { Id = 5, Navn = "Dørmiljø 5", FileName = "dormiljo-5.pdf", Rekkefolge = 5 },
            new DoorEnvironmentDocument { Id = 6, Navn = "Dørmiljø 6", FileName = "dormiljo-6.pdf", Rekkefolge = 6 },
            new DoorEnvironmentDocument { Id = 7, Navn = "Dørmiljø 7", FileName = "dormiljo-7.pdf", Rekkefolge = 7 },
            new DoorEnvironmentDocument { Id = 8, Navn = "Dørmiljø 8", FileName = "dormiljo-8.pdf", Rekkefolge = 8 },
            new DoorEnvironmentDocument { Id = 9, Navn = "Dørmiljø 9", FileName = "dormiljo-9.pdf", Rekkefolge = 9 }
        );

        modelBuilder.Entity<KoblingsKategori>().HasData(
            new KoblingsKategori { Id = 1, Navn = "ARX", Beskrivelse = "Koblingsskjema og dokumentasjon for ARX.", Ikon = "krets-brikke", Farge = "oransje", Rekkefolge = 1, Gruppe = "Adgangskontroll", Produsent = "ARX" },
            new KoblingsKategori { Id = 2, Navn = "Salto", Beskrivelse = "Koblingsskjema og dokumentasjon for Salto.", Ikon = "krets-modul", Farge = "gronn", Rekkefolge = 2, Gruppe = "Adgangskontroll", Produsent = "Salto" },
            new KoblingsKategori { Id = 3, Navn = "Diverse", Beskrivelse = "Andre systemer og koblingsløsninger.", Ikon = "krets-bryter", Farge = "gul", Rekkefolge = 3, Gruppe = "Andre" },
            new KoblingsKategori { Id = 4, Navn = "Prinsippskisser", Beskrivelse = "Prinsippskisser og generelle koblingsskjema.", Ikon = "krets-dokument", Farge = "rosa", Rekkefolge = 4, Gruppe = "Andre" }
        );

        modelBuilder.Entity<NedlastningsKategori>().HasData(
            new NedlastningsKategori { Id = 1, Navn = "Salto Space", Beskrivelse = "Oppsett, dørmiljø, kortlesere og rettigheter.", Farge = "brun", Rekkefolge = 1, Gruppe = "Adgangskontroll", Produsent = "Salto" },
            new NedlastningsKategori { Id = 2, Navn = "Salto KS", Beskrivelse = "Skybasert adgangskontroll og brukere.", Farge = "bla", Rekkefolge = 2, Gruppe = "Adgangskontroll", Produsent = "Salto" },
            new NedlastningsKategori { Id = 3, Navn = "ARX", Beskrivelse = "Konfigurasjon av sentraler, dørkort og I/O.", Farge = "gronn", Rekkefolge = 3, Gruppe = "Adgangskontroll", Produsent = "ARX" },
            new NedlastningsKategori { Id = 4, Navn = "iLOQ", Beskrivelse = "Digital sylinder, nøkler og administrasjon.", Farge = "gra", Rekkefolge = 4, Gruppe = "Låssystem", Produsent = "iLOQ" }
        );

        modelBuilder.Entity<TicketKategori>().HasData(
            new TicketKategori { Id = 1, Navn = "Service", Gruppe = TicketKategoriGruppe.Board, Rekkefolge = 1 },
            new TicketKategori { Id = 2, Navn = "Bestilling", Gruppe = TicketKategoriGruppe.Board, Rekkefolge = 2 },
            new TicketKategori { Id = 3, Navn = "Prosjekt", Gruppe = TicketKategoriGruppe.Board, Rekkefolge = 3 },
            new TicketKategori { Id = 4, Navn = "Adgangskontroll", Gruppe = TicketKategoriGruppe.Type, Rekkefolge = 1 },
            new TicketKategori { Id = 5, Navn = "Lås", Gruppe = TicketKategoriGruppe.Type, Rekkefolge = 2 },
            new TicketKategori { Id = 6, Navn = "Kamera", Gruppe = TicketKategoriGruppe.Type, Rekkefolge = 3 }
        );

        modelBuilder.Entity<HjemmesideTekst>().HasData(
            new HjemmesideTekst
            {
                Id = 1,
                Tittel = "Itlock Full Kontroll",
                Ingress = "Internt verktøy for prosjektering, befaring og det daglige arbeidet med dørpakker, komponenter og krav. Velg hvem du er, så finner du raskt det du trenger.",
                MontorerTittel = "For montører",
                MontorerBeskrivelse = "Guide, befaring og vedlegg til bruk i felt",
                ProsjektlederTittel = "For prosjektledere",
                ProsjektlederBeskrivelse = "Systemer, prosjektering og prosjekter",
                AdminTittel = "For admin",
                AdminBeskrivelse = "Opprett og vedlikehold grunnlagsdata",
            }
        );

        modelBuilder.Entity<TilbudForside>().HasData(
            new TilbudForside
            {
                Id = 1,
                Navn = "Standard - Lås & beslag",
                Innhold =
"""
# Tilbudsforutsetninger og forbehold
Dette tilbudet er utarbeidet på bakgrunn av mottatt grunnlag fra byggherre/entrepenør/arkitekt og vedlagt beslagsliste.

Tilbudet inkluderer ikke HEPRO dørbladlesere til sengerommene da jeg regner med kommunen leverer dette.

Forutsetter at elektro medtar UPS hvis ikke kan dette leveres og vil da komme tillegg.

## Montering
Montasje, rigg, drift og kjøring er inkludert i tilbudet.

## Betalingsbetingelser
Netto pr. 30 dager.
Varer leveres og faktureres ved oppstart – eller iht. fremdriftsplan.
Montasje faktureres etter fremdrift – eller iht. kontraktens faktureringsbetingelser.

## Fremdrift og kommunikasjon
Gjeldende fremdriftsplan legges til grunn og anses som førende for fremdrift.
E-post regnes som skriftlig kommunikasjon dersom annet ikke er avtalt.

## Leveringstid
Normalt 4–5 uker.

## Tilbudets gyldighet
Tilbudet er gyldig i 30 dager fra tilbudsdato.

## Låssystem
Låssystem leveres med patenterte nøkler. Antall nøkler leveres iht. oppgitt mengde. Dersom antall ikke er oppgitt, avregnes dette etter at låsplan er godkjent.
Låsplan omfatter én (1) gangs utarbeidelse av produksjonsgrunnlag. Endringer etter produksjonsgrunnlag belastes etter medgått tid.
Endring til annet låssystem enn tilbudt kan medføre priskonsekvens.

## Endrings- og regningsarbeid
Endrings- og/eller regningsarbeid utføres kun ved skriftlig bestilling.

# Beslag

## Automatikker (slagdør)
For dører med slagdørautomatikk må det legges inn spikerslag/forsterkning i dør. Dører med overlysfelt må ha spikerslag minimum 100 mm over karm for montering av slagdørautomatikk.
Slagdørautomatikk forutsettes levert med standard arm/glideskinne på karmside. Spesialarm kan medføre tillegg og avregnes.
Døråpner skal monteres utenfor dørens slagradius, være godt synlig og plasseres med betjeningshøyde 0,8–1,1 m over gulv. Prosjekteres av RIE.
Dørbladbredde på dører med dørautomatikk må være minimum 750 mm. Ved doble dører der aktivt felt er større enn passivt, tas forbehold om at aktivt dørblad alene dekker nødvendig rømningsbredde.

## CE-godkjenning og servicekrav
Alle automatikker og tilhørende sikkerhetsutstyr er prosjektert i samsvar med gjeldende regelverk og krav i Maskindirektivet og NS-EN 16005.
Automatikker skal CE-godkjennes som del av installasjonen og skal minimum ha årlig service/vedlikehold utført av kompetent personell. Ved manglende service, bortfaller CE sertifisering og det kan påvirke funksjon, sikkerhet og garanti.

## Elektriske sluttstykker / motorlås / solenoidlås
Karm–dørblad klaring må være korrekt: 3 mm ± 2 mm.
Dørprodusent må hensynta listetrykk, utfresing og plassering av låskasse.
Dørprodusent må melde tilbake dersom andre stolper må benyttes for å tilfredsstille krav/godkjenninger.
Stolpe til el. sluttstykke er tilfeldig valgt – eventuell endring avregnes.
Dersom adgangskontroll benytter balansert tilbakemelding, kan det kreves sluttstykker med mikrobryter (STEP) – endring avregnes.

## Panikkbeslag
Dører med panikkbeslag må være utført slik at begge dørblader kan åpnes samtidig ved rømning – ansvar dørprodusent.
Montering forutsetter ferdig dørmiljø og gulv.

# Dørprodusent og elektro

## Dørleverandør medtar (Ld i beslagliste)
Hengsler, låskasser uten mikrobryter, mekaniske sluttstykker, innfelte skåter, karmoverføring med rørføring og trekkertråd ferdig montert, samt skyvedørsautomatikker komplett.
Alle FG-godkjente dører leveres med godkjent bakkantsikring.
Dørblad/karm skal være forboret/gjenget/forsterket for tilbudte produkter (F i beslagliste).
Dørprodusent må melde tilbake dersom prosjektert stolpe til elektrisk sluttstykke må endres.

## Elektroleverandør/RIE medtar (Le i beslagliste)
Alle beslag merket Le i beslagliste.
All kabling, rørføringer, bokser, strømforsyninger med batteribackup, tilkobling til brannvarslingsanlegg.
230V driftsspenning og sentral UPS medtas av elektro. Dersom ikke annet er presisert, leveres elektriske lås som 24VDC.
Det må være minimum 16 mm klaring mellom karm og veggutsparing for plass til kabler i dørmiljø.
Ferdige føringsveier forutsettes slik at synlig kabel ikke forekommer.

# Garanti

## Garantivilkår
Utstyr skal vedlikeholdes iht. instruks i FDV. Vedlikehold skal utføres av kompetent/opplært personell og kunne dokumenteres.
Dokumentasjon skal vise: hva, når og hvem. Manglende dokumentasjon/feil vedlikehold medfører bortfall av garanti og reklamasjonsrett.
"""
            }
        );
    }
}
