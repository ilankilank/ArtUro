# Errata corrige della Biblioteca di ArtUro — indice e criteri

Prima serie: **73 saggi di `01_Percorsi_Tematici_e_Sintesi`**. Data dell'esame: **7 novembre 2026**. Un documento distinto per ogni saggio, organizzato nelle stesse sei sottocartelle dell'originale; ciascuna scheda resta entro 2000 parole, compresi apparato e collegamenti.

## Come usare le schede

L'esame è una revisione critica mirata: seleziona affermazioni storiche, tecniche, bibliografiche e interpretative problematiche. Non costituisce una certificazione esaustiva di tutti i dati, di tutte le citazioni o di tutti i link presenti nei saggi. Le schede non sono riscritture degli originali.

Ogni documento identifica il file esaminato, la sua impronta SHA-256 e le righe dei passaggi discussi. Le righe sono numerate da 1 e si riferiscono alla versione identificata dall'impronta; dopo una revisione possono cambiare. Per ritrovare un punto usare anche la frase riportata. Se l'impronta dell'originale è diversa, riesaminare il rilievo prima di applicarlo: potrebbe essere già superato.

Si distinguono tre tipi di rilievo:

- **Errore o incoerenza accertabile:** contrasto documentato con una fonte pertinente oppure contraddizione interna, con proposta di rettifica.
- **Problema interpretativo o metodologico:** giudizi assoluti, nessi causali non dimostrati, categorie sovrapposte o inferenze presentate come fatti. Sono argomenti di revisione, non refusi da sostituire automaticamente.
- **Verifica o integrazione necessaria:** un primato, una citazione, un materiale o una lettura richiede un riscontro più preciso. La mancata verifica non dimostra che l'affermazione sia falsa.

Quando non sono emersi errori fattuali accertati nei passaggi riscontrati, la scheda lo dichiara. Le fonti esterne sono collegate accanto al rilievo che sostengono; non convalidano automaticamente tutto il documento. Le osservazioni critiche basate sul testo rimandano alle sue righe. Non sono state riprodotte integralmente fonti esterne.

## Stato preliminare del repository e delle copie locali

Il repository Git è `Arte/ArtUro`, ramo `main`. Al controllo iniziale, `HEAD` e il riferimento locale `origin/main` coincidevano al commit `20df883` del 20 ottobre 2026. Erano già presenti **56 file tracciati modificati** e ulteriori file non tracciati, comprese revisioni dei saggi e nuove aggiunte. La coincidenza dei riferimenti non implica che queste revisioni siano salvate su GitHub.

La verifica diretta del ramo remoto con `git ls-remote` non ha fornito un risultato: il primo tentativo ha segnalato un problema di risoluzione/rete; il secondo non ha completato ed è stato interrotto. **Lo stato attuale del server GitHub non è quindi certificato.** Non sono stati eseguiti pull, fetch, checkout, reset, stash, commit, sincronizzazioni o ricompilazioni.

Prima della revisione, il confronto SHA-256 dei **146 file già presenti** ha mostrato contenuti identici in queste tre sedi:

- `Arte/ArtUro/Biblioteca` — biblioteca del repository;
- `Arte/ArtUro/ArtUro.Mac/bin/Release/net9.0/Biblioteca` — biblioteca accanto all'app indicata dall'utente;
- `Arte/Biblioteca` — ulteriore copia locale.

I nuovi documenti di questa serie sono aggiunti nella sola cartella `03_Errata_Corrige` delle tre sedi. La biblioteca accanto all'eseguibile ha precedenza nel normale caricamento di ArtUro; il catalogo legge ricorsivamente i file Markdown. Non è stato necessario modificare il programma o gli indici preesistenti. Se il catalogo era già aperto, può essere necessario riaprirlo per rileggere i nuovi documenti.

## Variazione locale osservata durante l'esame

Nel controllo successivo alla stesura delle 73 schede, l'impronta della monografia `02_Monografie_Artisti/02_Romanticismo_e_Visionari_Ottocento/william_turner_fortuna_critica_guida_completa.md` nel repository era diversa da quella rilevata all'inizio. Le altre due copie conservavano l'impronta iniziale. La variazione è stata lasciata integralmente nella versione corrente, senza tentare ripristini o allineamenti degli originali. È esterna al corpus di questa prima serie di errata corrige.

## Perimetro e prosecuzione

Questa serie copre il primo blocco richiesto. Le **72 monografie di `02_Monografie_Artisti` non sono incluse** in questa tranche, per coordinare l'eventuale prosecuzione con le revisioni dell'utente. Nessun saggio originale è stato aperto in scrittura, sostituito o ripristinato.

## Documenti per saggio

### 01 Simbolismo e Iconologia

- [Arte bizantina, icona e mosaico](01_Percorsi_Tematici_e_Sintesi/01_Simbolismo_e_Iconologia/errata_arte_bizantina_teologia_icona_mistica_mosaico.md)
- [Manierismo, artificio e linea serpentinata](01_Percorsi_Tematici_e_Sintesi/01_Simbolismo_e_Iconologia/errata_artificio_manierismo_linea_serpentinata_capriccio_el_greco.md)
- [Atlante dei simboli e degli archetipi](01_Percorsi_Tematici_e_Sintesi/01_Simbolismo_e_Iconologia/errata_atlante_guida_completa_simbolismo_arte_archetipi_iconologia.md)
- [Vermeer e la quiete di Delft](01_Percorsi_Tematici_e_Sintesi/01_Simbolismo_e_Iconologia/errata_epoca_oro_delft_vermeer_geometria_quiete_olanda.md)
- [Mare e costa nel paesaggio europeo](01_Percorsi_Tematici_e_Sintesi/01_Simbolismo_e_Iconologia/errata_mare_costa_poetica_paesaggio_litoraneo.md)
- [Orientalismo, viaggio e immaginario](01_Percorsi_Tematici_e_Sintesi/01_Simbolismo_e_Iconologia/errata_orientalismo_viaggio_immaginario_guida_completa.md)
- [Fondo oro, Giotto e pittura del Trecento](01_Percorsi_Tematici_e_Sintesi/01_Simbolismo_e_Iconologia/errata_oro_eternita_risveglio_uomo_giotto_duccio_simone_martini.md)
- [Hammershøi e la stanza vuota](01_Percorsi_Tematici_e_Sintesi/01_Simbolismo_e_Iconologia/errata_poetica_stanza_vuota_hammershoi_intimismo_silenzio.md)
- [Primitivi fiamminghi, olio e specchio](01_Percorsi_Tematici_e_Sintesi/01_Simbolismo_e_Iconologia/errata_primitivi_fiamminghi_olio_specchio_dettaglio_van_eyck_memling.md)
- [Rinascimento nordico, Dürer e Riforma](01_Percorsi_Tematici_e_Sintesi/01_Simbolismo_e_Iconologia/errata_rinascimento_nordico_durer_cranach_holbein_grunewald.md)
- [Rococò e feste galanti](01_Percorsi_Tematici_e_Sintesi/01_Simbolismo_e_Iconologia/errata_rococo_feste_galanti_leggerezza_eros_watteau_boucher_fragonard.md)
- [Simbolismo belga e città morta](01_Percorsi_Tematici_e_Sintesi/01_Simbolismo_e_Iconologia/errata_simbolismo_belga_citta_morta_silenzio.md)
- [Simbolismo nero, Belgio ed Europa centrale](01_Percorsi_Tematici_e_Sintesi/01_Simbolismo_e_Iconologia/errata_simbolismo_nero_belgio_est_solipsismo_chimere_guida_completa.md)
- [Simbolismo nella pittura europea](01_Percorsi_Tematici_e_Sintesi/01_Simbolismo_e_Iconologia/errata_simbolismo_pittura_guida_completa.md)
- [Simbolismo slavo e baltico](01_Percorsi_Tematici_e_Sintesi/01_Simbolismo_e_Iconologia/errata_simbolismo_slavo_baltico_sinfonia_mistica.md)
### 02 Romanticismo e Sublime

- [Notturno scientifico, fiamma e alchimia](01_Percorsi_Tematici_e_Sintesi/02_Romanticismo_e_Sublime/errata_alchimia_ombra_notturno_scientifico_fiamma_guida_completa.md)
- [Piranesi, rovine e spazi labirintici](01_Percorsi_Tematici_e_Sintesi/02_Romanticismo_e_Sublime/errata_architettura_incubo_piranesi_rovine_labirinti_guida_completa.md)
- [Catastrofe, apocalisse e sublime geologico](01_Percorsi_Tematici_e_Sintesi/02_Romanticismo_e_Sublime/errata_estetica_catastrofe_apocalisse_sublime_geologico_guida_completa.md)
- [Aivazovsky, Kuindzhi e paesaggio dell'Est](01_Percorsi_Tematici_e_Sintesi/02_Romanticismo_e_Sublime/errata_onde_cristallo_notturni_steppa_aivazovsky_kuindzhi_levitan.md)
- [Paesaggio, scienza e identità nel Nuovo Mondo](01_Percorsi_Tematici_e_Sintesi/02_Romanticismo_e_Sublime/errata_paesaggio_scienza_identita_nuovo_mondo_guida_completa.md)
- [Romanticismo e poetica del sublime](01_Percorsi_Tematici_e_Sintesi/02_Romanticismo_e_Sublime/errata_romanticismo_sublime_guida_completa.md)
- [Barbizon e pittura all'aperto](01_Percorsi_Tematici_e_Sintesi/02_Romanticismo_e_Sublime/errata_scuola_barbizon_foresta_fontainebleau_nascita_plein_air.md)
- [Sublime artico, Iperborea e paesaggi spirituali](01_Percorsi_Tematici_e_Sintesi/02_Romanticismo_e_Sublime/errata_sublime_artico_iperborea_panteismo_nordico_guida_completa.md)
- [Caravaggio e tenebrismo europeo](01_Percorsi_Tematici_e_Sintesi/02_Romanticismo_e_Sublime/errata_teatralita_tenebra_caravaggismo_tenebrismo_europeo.md)
- [Tonalismo e notturno americano](01_Percorsi_Tematici_e_Sintesi/02_Romanticismo_e_Sublime/errata_tonalismo_spettrale_notturno_americano.md)
### 03 Estetica Teoria e Linguaggi Visivi

- [Alto Rinascimento e idea di armonia](01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/errata_apogeo_rinascimento_armonia_leonardo_michelangelo_raffaello.md)
- [Barocco trionfale e infinito](01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/errata_barocco_trionfale_estasi_volta_celeste_bernini_cortona_pozzo.md)
- [Carne, macello e pietà della materia](01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/errata_carne_macello_pieta_materia_rembrandt_soutine_guida_completa.md)
- [Non finito e tela aperta](01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/errata_estetica_non_finito_dall_idea_alla_tela_aperta_guida_completa.md)
- [Dalla macchia al pixel](01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/errata_estetica_non_finito_parte_2_dalla_macchia_al_pixel_pixel_art.md)
- [De Stijl, Bauhaus e spazio moderno](01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/errata_forma_funzione_destijl_bauhaus_costruzione_spazio_moderno.md)
- [Atomo visivo e storia della luce](01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/errata_frazione_atomo_visivo_evoluzione_luce_moderna_guida_completa.md)
- [Piero della Francesca e prospettiva](01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/errata_geometria_grazia_piero_della_francesca_umanesimo_prospettiva.md)
- [Impressionismo, luce e vita moderna](01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/errata_impressionismo_luce_fugace_vita_moderna_monet_degas_renoir.md)
- [Mostruoso, capriccio e maschera grottesca](01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/errata_inconscio_mostruoso_capriccio_maschera_grottesca_guida_completa.md)
- [Cuvier, paleontologia e arti figurative](01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/errata_influenza_georges_cuvier_paleontologia_arte_figurativa.md)
- [Divisionismo, Segantini e Previati](01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/errata_luce_alpina_divisionismo_panteismo_segantini_previati.md)
- [Macchiaioli e luce toscana](01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/errata_macchiaioli_verismo_luce_toscana_fattori_lega_signorini.md)
- [Scultura romanica e cattedrali gotiche](01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/errata_materia_scolpita_architettura_luce_romanico_cattedrali_gotiche.md)
- [Mito cavalleresco e modernità industriale](01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/errata_mito_cavalleresco_fuga_modernita_industriale_guida_completa.md)
- [Neoclassicismo, antico e virtù civica](01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/errata_neoclassicismo_ragione_antico_eroismo_david_canova_ingres.md)
- [Pioniere dell'astrazione spirituale](01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/errata_pioniere_invisibile_astrazione_spirituale.md)
- [Taoismo, tecnologia e cosmotecnica](01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/errata_taoismo_tecnologia_macchinico_mito_alchimia_cosmotecnica_guida_completa.md)
- [Colore veneto e tonalismo](01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/errata_trionfo_colore_veneto_giorgione_tiziano_tintoretto_bellini.md)
- [Western revisionista e passaggi fra media](01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/errata_western_revisionista_storia_mito_frontiera_cinema_animazione_videogiochi_guida_completa.md)
### 04 Avanguardie e Modernismo

- [Espressionismo ed esistenzialismo visivo](01_Percorsi_Tematici_e_Sintesi/04_Avanguardie_e_Modernismo/errata_espressionismo_visivo_guida_completa.md)
- [Primo Futurismo italiano](01_Percorsi_Tematici_e_Sintesi/04_Avanguardie_e_Modernismo/errata_futurismo_italiano_dinamismo_plastico_simultaneita.md)
- [Metafisica, Dada e Surrealismo](01_Percorsi_Tematici_e_Sintesi/04_Avanguardie_e_Modernismo/errata_metafisica_dada_surrealismo_guida_completa.md)
- [Nuova Oggettività e sguardo chirurgico](01_Percorsi_Tematici_e_Sintesi/04_Avanguardie_e_Modernismo/errata_nuova_oggettivita_realismo_magico_sguardo_chirurgico_guida_completa.md)
- [Post-impressionismo, forma e colore](01_Percorsi_Tematici_e_Sintesi/04_Avanguardie_e_Modernismo/errata_post_impressionismo_forma_colore_anima_van_gogh_cezanne_gauguin.md)
- [Realismo magico e Weimar](01_Percorsi_Tematici_e_Sintesi/04_Avanguardie_e_Modernismo/errata_realismo_magico_nuova_oggettivita_weimar.md)
- [Suprematismo e Costruttivismo russo](01_Percorsi_Tematici_e_Sintesi/04_Avanguardie_e_Modernismo/errata_suprematismo_costruttivismo_russo_malevic_tatlin.md)
- [Surrealismo femminile e Messico](01_Percorsi_Tematici_e_Sintesi/04_Avanguardie_e_Modernismo/errata_surrealismo_magico_femminile_messico.md)
- [Surrealismo nero e alchimia boema](01_Percorsi_Tematici_e_Sintesi/04_Avanguardie_e_Modernismo/errata_surrealismo_nero_alchimia_boema.md)
### 05 Illustrazione Fiaba e Grafica

- [Pittura romana, Pompei ed Ercolano](01_Percorsi_Tematici_e_Sintesi/05_Illustrazione_Fiaba_e_Grafica/errata_affreschi_pompei_quattro_stili_archeologia_pittura_romana.md)
- [Epoca d'oro dell'illustrazione](01_Percorsi_Tematici_e_Sintesi/05_Illustrazione_Fiaba_e_Grafica/errata_epoca_oro_illustrazione_guida_completa.md)
- [Fantascienza visionaria e Métal Hurlant](01_Percorsi_Tematici_e_Sintesi/05_Illustrazione_Fiaba_e_Grafica/errata_fantascienza_visionaria_metal_hurlant_fumetto_arte.md)
- [Gotico internazionale e cultura di corte](01_Percorsi_Tematici_e_Sintesi/05_Illustrazione_Fiaba_e_Grafica/errata_fasto_gotico_internazionale_pisanello_gentile_fratelli_limbourg.md)
- [Merian, Haeckel, Blossfeldt e forme naturali](01_Percorsi_Tematici_e_Sintesi/05_Illustrazione_Fiaba_e_Grafica/errata_forme_natura_geometrie_viventi_merian_haeckel_blossfeldt.md)
- [Incisione fantastica fra Manierismo e Seicento](01_Percorsi_Tematici_e_Sintesi/05_Illustrazione_Fiaba_e_Grafica/errata_incisione_fantastica_manierismo_seicento.md)
- [Japonisme, linea ornamentale e Art Nouveau](01_Percorsi_Tematici_e_Sintesi/05_Illustrazione_Fiaba_e_Grafica/errata_linea_ornamentale_japonisme_art_nouveau_guida_completa.md)
- [Preraffaelliti della prima ora](01_Percorsi_Tematici_e_Sintesi/05_Illustrazione_Fiaba_e_Grafica/errata_preraffaelliti_prima_ora_rivoluzione_ottica.md)
- [Fiaba, illustrazione e Disney](01_Percorsi_Tematici_e_Sintesi/05_Illustrazione_Fiaba_e_Grafica/errata_riscoperta_fiaba_700_800_illustratori_golden_age_disney_biancaneve.md)
- [Ukiyo-e fra Edo e Meiji](01_Percorsi_Tematici_e_Sintesi/05_Illustrazione_Fiaba_e_Grafica/errata_ukiyo_e_immaginario_fluttuante_edo_meiji_guida_completa.md)
- [Xilografia e romanzo senza parole](01_Percorsi_Tematici_e_Sintesi/05_Illustrazione_Fiaba_e_Grafica/errata_xilografia_avanguardia_romanzo_senza_parole.md)
### 06 Musei e Collezioni

- [Kunsthistorisches Museum di Vienna](01_Percorsi_Tematici_e_Sintesi/06_Musei_e_Collezioni/errata_kunsthistorisches_vienna_natura_conoscenza_potere.md)
- [Musei Vaticani: corpi, fede e memoria](01_Percorsi_Tematici_e_Sintesi/06_Musei_e_Collezioni/errata_musei_vaticani_corpi_fede_memoria_antico.md)
- [Prado: autorità e invenzione dello sguardo](01_Percorsi_Tematici_e_Sintesi/06_Musei_e_Collezioni/errata_museo_prado_autorita_invenzione_sguardo.md)
- [National Gallery: luce, materia e invenzione](01_Percorsi_Tematici_e_Sintesi/06_Musei_e_Collezioni/errata_national_gallery_londra_luce_materia_invenzione.md)
- [Palazzo Pitti: Palatina e Arte Moderna](01_Percorsi_Tematici_e_Sintesi/06_Musei_e_Collezioni/errata_palazzo_pitti_palatina_arte_moderna_trenta_opere.md)
- [Pinacoteca di Brera: corpi, spazio e storia](01_Percorsi_Tematici_e_Sintesi/06_Musei_e_Collezioni/errata_pinacoteca_brera_corpi_spazio_storia.md)
- [Rijksmuseum: quotidiano e identità](01_Percorsi_Tematici_e_Sintesi/06_Musei_e_Collezioni/errata_rijksmuseum_luce_vita_quotidiana_identita.md)
- [Uffizi: sacro, mito e ritratto](01_Percorsi_Tematici_e_Sintesi/06_Musei_e_Collezioni/errata_uffizi_firenze_collezione_dinastica_sguardo_visitatore.md)

