# osu!piano für osu!(lazer)

Der Desktop-Client enthält ein eigenes Piano-Regelwerk mit 1 bis 88 Spuren. Bei MIDI-Keyboard-Presets zeigt die Klaviatur die konfigurierte Note mit Oktavnummer (z. B. C4 oder F#4). Fallende Noten und Hold-Köpfe zeigen den Tonnamen (C oder F#). C4 entspricht MIDI 60. Im MIDI-Layout wechseln Tastenbeleuchtung und Noten an jedem C zwischen Blau und Orange. Die Oktave ganz links beginnt blau, auch wenn nur ein Teil davon sichtbar ist. Schwarze Tasten verwenden dazu Indigo und Kupferorange.

Die Songbibliothek bleibt lokal. Zum Ausprobieren gibt es eine [erste Partitur](FIRST-SONG.md) und [Importbeispiele](examples/piano-import/README.md). Weitere Packs lädt das Spiel über den Songbrowser.

In Standard-lazer unter **Einstellungen → Gameplay → osu!piano → Songs** nach einem Pack oder Song suchen. Nach Tastenzahl und Bibliotheksstatus filtern: **Not owned** zeigt fehlende Packs, **Outdated** zeigt ältere oder unvollständige Packs. Das Download-Symbol importiert das ganze Set. Ein Klick auf die anschließende osu!-Benachrichtigung öffnet das Beatmapset.

## Starten

Du brauchst Git, Python 3.11 oder neuer und das .NET SDK 10. Führe im Projektstamm einmal das Setup aus und starte danach den Desktop-Client. Der erste Build lädt NuGet-Pakete.

```sh
python3 setup-lazer.py
dotnet run --project lazer/osu.Desktop/osu.Desktop.csproj -c Debug
```

Das Setup lädt den festgelegten [osu!-Quellstand](https://github.com/ppy/osu/commit/8a665636a339c5a2f63ddc84bba9cf972ca4cca7) und wendet [die Piano-Änderungen](patches/lazer.patch) an. Mit `python3 setup-lazer.py --source /pfad/zum/osu-repo` kannst du ein lokales Git-Repository mit diesem Commit verwenden. Das Setup ergänzt fehlende Dateien und bricht bei abweichenden lokalen Dateien ab.

Git erfasst unter `lazer/` die beiden Piano-Projekte und die Piano-Tests. Änderungen an den übrigen osu!-Dateien gehören in `patches/lazer.patch`. Wer das Setup wiederholt, sollte bei einem Konflikt die betroffene Datei zuerst außerhalb von `lazer/` sichern.

1. In der Modusauswahl **osu!piano** wählen. Unter den Songfiltern konvertierte Beatmaps einblenden. osu!- und Mania-Maps lassen sich damit im Piano-Modus spielen.
2. In den Einstellungen unter **Tastenbelegungen → osu!piano** ein gespeichertes Profil öffnen. Bei einer Neuinstallation ist **Computer keyboard** aktiv. **25-key MIDI** verwendet 25 MIDI-Tasten von C3 bis C5.
3. **+ New profile** legt einen Entwurf an. **MIDI keyboard** bietet 25, 37, 49, 61 und 88 Tasten. Über **Lowest note** oder **Detect from keyboard** lässt sich der Startton an das Instrument anpassen.
4. Unter **Custom keys** die Anzahl (1–88) einstellen. Unter **Gameplay layout** zwischen **Circles**, **Rectangles**, **MIDI** und **Own Skin** wählen. **Own Skin** wiederholt die Tasten und Noten der ersten beiden Spalten aus dem 7K-Mania-Abschnitt des aktiven Skins über die gesamte Reihe. Spurbeleuchtung, Trefferanimationen, Wertungsanzeigen und Hitsounds stammen ebenfalls aus dem aktiven Skin. Eine Trennlinie markiert die Mitte. Kreise landen in farbigen Ringen, Rechtecke auf abwechselnd weißen und schwarzen Tasten. Im Kreis-Layout erscheinen Haltenoten als durchgehende Kapseln mit abgerundeten Enden in der Breite einer Tap-Note. Die rechteckigen Tasten zeigen ihre primäre Belegung. Beide Formen verwenden abwechselnd blaue und orange Glasnoten. Bei gehaltenen Noten leuchtet die Spur in der Notenfarbe. Im benutzerdefinierten MIDI-Layout tragen Klaviertasten und fallende Noten den Namen der zugewiesenen Eingabetaste. Die Vorschau und das gespeicherte Profil enthalten die belegten Spuren. Jede Zeile trägt den Namen der primär belegten Taste. **Primary** und **Alternate** können dieselbe Spur auslösen. Zum Ändern der Position auf der Klaviatur, Entfernen der zweiten Belegung oder Löschen der Spur den Namen links anklicken. **Assign in order** erfasst alle Eingänge nacheinander. **Learn MIDI range…** erfasst die tiefste und höchste Taste. Esc bricht eine laufende Erfassung ab.
5. **Save only** speichert den Entwurf, **Save & use** aktiviert ihn zusätzlich. Ein gespeichertes Profil lässt sich über **Use profile** aktivieren. Im Menü **•••** kann man ein Profil umbenennen oder löschen. Beim Löschen des letzten Profils werden beide Startprofile wiederhergestellt und **Computer keyboard** aktiviert.

Die MIDI-Presets mit 25 und 37 Tasten beginnen bei C3, mit 49 und 61 Tasten bei C2 und mit 88 Tasten bei A0. Eine senkrechte Linie trennt die Oktaven vor jedem neuen C. Weiße Tasten und ihre Noten nutzen die volle Tastenbreite. Schwarze Tasten liegen kürzer und schmaler über den Zwischenräumen. Ihre Noten fallen an derselben Position, bei Akkorden vor den weißen Noten. Der Spurhintergrund ist einheitlich dunkel.

In **Key profiles** lässt sich die Priorität am Griff links neben dem Profil per Drag & Drop ändern. Bei nativen Piano-Charts gewinnt zuerst die exakte Tastenanzahl: das aktive Profil oder andernfalls das erste passende in der Liste. Ohne passende Größe erzeugt das Spiel eine chromatische MIDI-Klaviatur ab C und übernimmt passende gespeicherte Tastenbindungen. 32K reicht dann von C3 bis G5. Die Feldlinien stehen an den Oktavgrenzen. Für 86 bis 88 Tasten beginnt die Klaviatur bei A0, damit sie im unterstützten Bereich bis C8 bleibt. Bei Mania- und osu!-Konvertierungen bestimmt weiterhin das aktive Profil die Breite.

Profile liegen unter `Osu-Piano/profiles.json` im lokalen Anwendungsdaten-Verzeichnis. Änderungen am Entwurf werden erst beim Speichern wirksam.

## Piano-Beatmaps im Desktop-Editor erstellen

Im eigenen Desktop-Client **osu!piano** auswählen und den Beatmap-Editor öffnen. In **Song Setup** (F4) unter **Key count** die Tastenzahl von 1 bis 88 einstellen. In **Compose** lassen sich mit **2** einzelne Noten und mit **3** Haltenoten setzen.

Für eine Kopie die gewünschte Mania- oder Piano-Schwierigkeit im Editor öffnen. Unter **File → Create new difficulty → osu!piano** die Kopie wählen. Sie übernimmt Spuren, Akkorde, Holds und Timing. Beim Verkleinern verteilt der Editor belegte Spuren auf die verbleibenden Tasten. Braucht ein Akkord mehr Tasten als verfügbar sind, bleibt die Schwierigkeit in ihrer bisherigen Größe.

**Song Setup → Hit sounds** speichert den Klang pro Schwierigkeit. **Regular hitsounds** verwendet die Hitsounds der Map oder des Skins. **Piano**, **Marimba**, **Celesta**, **Tines** und **Pluck** spielen die Tonhöhe der jeweiligen Spur. Die Begleitspur läuft weiter. Bei MusicXML-Importen ersetzt das Instrument die gerenderte Klavierspur.

## Als DLL im regulären osu!(lazer) spielen

Die [Kurzanleitung für den ersten Song](FIRST-SONG.md) führt mit der DLL und „Hot Cross Buns“ vom Installieren bis zu den ersten drei Tönen.

Jeder Desktop-Build erzeugt im Projektstamm unter `artifacts/rulesets/Debug/` bzw. `artifacts/rulesets/Release/` die Datei `osu.Game.Rulesets.Piano.dll`. Öffne in den Einstellungen von lazer den osu!-Ordner, kopiere diese Datei in den Unterordner `rulesets` und starte lazer neu. Oben erscheint das Klaviatur-Icon. Über **Einstellungen → Gameplay → osu!piano → Key profiles** erreichst du den Profileditor. Wenn du gerade in den Tastenbelegungen bist, klicke zuerst unten links auf **back**.

Getestete Desktop-Version: **2026.1117.0-lazer**. Im offiziellen Client lassen sich osu!-Standard-Maps mit eingeblendeten Konvertierungen wählen. Das Anzeigen nativer Mania-Maps für osu!piano in der Songauswahl ist eine Erweiterung des Custom Clients.

Im regulären lazer speichern **File → Save** und **Strg+S** die Schwierigkeit in der lokalen Songbibliothek. Bei einem neuen Entwurf speichert auch **Save** im Dialog beim Verlassen des Editors. Nach der Speicherbestätigung lässt sie sich über die Songauswahl wieder öffnen. Beim Ändern der Tastenzahl fragt der Editor nach einer Bestätigung. Danach speichert er die Schwierigkeit und lädt sie mit der neuen Tastenzahl für Compose.

Für einen Build gegen eine entpackte Linux-AppImage nach dem Setup im Projektstamm ausführen und den Bibliothekspfad anpassen. Mit `-p:PianoInstallDirectory=/pfad/zum/rulesets-ordner` lässt sich die DLL beim Build zusätzlich in ein gewähltes Verzeichnis kopieren.

```sh
dotnet build lazer/osu.Game.Rulesets.Piano.Standalone -c Release -p:LazerReferenceDirectory=/pfad/zu/squashfs-root/usr/bin
```

## Piano-Charts per ZIP oder Songordner importieren

Nach Installation der DLL das Song-ZIP direkt ins lazer-Fenster ziehen. Enthaltene Piano-Sets und unterstützte Quellformate werden importiert. Ein Archiv ohne passenden Song löst eine Info-Meldung aus. Bei erneutem Import aktualisiert lazer das vorhandene lokale Piano-Set. Bei einzelnen MusicXML-Stücken wird die gleichnamige Schwierigkeit derselben Tastaturgröße ersetzt.

In lazer mit installierter Piano-DLL oder im eigenen Desktop-Client **Einstellungen → Gameplay → osu!piano** öffnen. Über **Import song → Import song folder…** den Song- oder Paketordner öffnen und **Import ‹Ordnername›** wählen. Der Import durchsucht auch die nächsten zwei Ordnerebenen und legt für jeden Song ein eigenes Beatmapset an. Mit der installierten DLL kann man den Ordner bei geöffneter Piano-Sektion ins Spielfenster ziehen, im eigenen Desktop-Client direkt auf das Importfeld. Im eigenen Desktop-Client ist das Feld zusätzlich unter **Tastenbelegungen → osu!piano** erreichbar. Jede passende Chart oder Pro-Keys-Schwierigkeit wird eine native osu!piano-Map im selben Beatmapset.

**24K- und 48K-bmson.** Lege die `.bmson`-Dateien und die referenzierten Audiodateien in den Songordner. Bei `keyboard-24k` bleiben alle 24 Tasten erhalten, bei `keyboard-24k-double` (auch `keyboard-24k-dp`) beide Blöcke mit zusammen 48 Tasten. Die erste Taste des zweiten Blocks liegt auf Spielspur 25. Wheel-Ereignisse bekommen eigene Spuren hinter den Klaviertasten, bei Double auf 49–52. Auf einem 49-Tasten-Profil bleiben die ersten 48 Belegungen erhalten. Die Wheel-Richtungen liegen dann auf ↑, ↓, ← und →, sofern diese Eingaben frei sind. Keysounds und Hintergrundkanäle werden beim Import zu einer WAV-Begleitspur gemischt. Pro Schwierigkeit werden bis zu 30 Minuten bmson-Audio unterstützt.

**MusicXML.** Importiere den Songordner mit einer Klavierpartitur als `.musicxml`, `.xml` oder `.mxl`. Beide Systeme teilen sich die für das Stück angegebene Klaviatur. Das MusicXML-Feld `osu-piano-keys` unter `identification/miscellaneous` bestimmt die Tastenzahl. Ohne explizite Größe gilt der Größenordner (z. B. `37-Keys` oder `37-Tasten`), bei freien Partituren ohne Angabe der volle Umfang A0–C8. Akkorde, Stimmen, Pausen, Haltebögen und Tempowechsel werden berücksichtigt. Songauswahl und Spiel verwenden dieselbe Klangfarbe. Das optionale MusicXML-Feld `osu-piano-tone` wählt `tines`, `marimba`, `celesta` oder `pluck`. Ohne Angabe erklingt der Flügel. Wiederholte Anschläge auf derselben Taste erhalten im Spiel eine Loslasspause; kurze Töne erscheinen als Einzeltasten. Im Spiel erklingt jede Taste erst beim Anschlag, auch zwischen den notierten Noten. Alle fünf Klangfarben decken 88 Tasten ab. MIDI-Anschlagstärke steuert die Lautstärke und wählt beim FluidR3-Flügel zusätzlich die Klangstufe. Auf der Computertastatur sowie bei Replays und Autoplay gilt ein fester Anschlag. Beim Halten klingt die Saite aus, beim Loslassen wird der Ton gedämpft. Das gilt auch für bereits importierte MusicXML-Partituren. Wiederholungen vor dem Export ausschreiben und transponierende Stimmen in klingender Tonhöhe exportieren. Der Import zeigt den Werktitel und die Schwierigkeit getrennt an. Mehrere MusicXML-Fassungen mit gleichem Titel und Komponisten erscheinen als Schwierigkeiten im selben Beatmapset. Das optionale Feld `osu-piano-difficulty` benennt die Schwierigkeit. Eine Datei `background.jpg` oder `background.png` im Songordner liefert das Hintergrundbild. Beim Ordnerimport kennzeichnet `song-pack.txt` den Packordner und enthält dessen Titel. Jede MusicXML-Partitur in einem direkten Unterordner ergibt eine Schwierigkeit.

**Rock Band 3 Pro Keys.** Ziehe einen Ordner mit der entpackten Chart-MIDI (`.mid` oder `.midi`) und einem zeitlich passenden, fertig gemischten Audiotrack (OGG, MP3, WAV oder FLAC) ins Importfeld. Bei mehreren Audiodateien den gewünschten Mix nach der MIDI-Datei benennen, etwa `notes.mid` und `notes.ogg`. Eine optionale `song.ini` liefert Titel, Interpret und Charter aus dem Abschnitt `[song]`. Jede belegte `PART REAL_KEYS_E/M/H/X`-Spur wird eine eigene Schwierigkeit. Die 25 spielbaren Tonhöhen entsprechen MIDI 48–72 (C3–C5). Bei MIDI-Profilen liegen die Noten auf diesen Tonhöhen. Kurze Noten bis zu einem Drittel eines Viertelschlags werden als Anschläge importiert, längere als Holds. Bereichswechsel und Phrasenmarker erzeugen keine zusätzlichen Tastenanschläge.

In der Songauswahl **osu!piano** wählen. Importierte Maps erscheinen auch bei ausgeblendeten Konvertierungen. **Group → Piano map origin** gruppiert native Piano-Maps, Mania-Konvertierungen und osu!-Konvertierungen. Über `origin=native`, `origin=mania` oder `origin=osu` lässt sich nach Herkunft filtern. `source=bmson` findet die bmson-Importe, `source=Rock` die Rock-Band-Importe.

## Konvertierung

Der Konverter übernimmt Tap-Zeitpunkte und Hold-Dauern aus der Beatmap. Die Quellspur einer Mania-Map oder die horizontale Position eines osu!-Objekts bestimmt die bevorzugte Hand und Tonlage. Innerhalb einer Phrase bleibt jede Hand in ihrer Oktave. Erst nach mindestens 350 ms Pause darf diese Hand in eine andere Oktave wechseln. Bei Holds zählt die Pause ab dem Loslassen. Pro Hand sind bis zu fünf gleichzeitige Tasten möglich. Wenn beide Hände ausgelastet sind oder keine passende Taste frei ist, entfällt das überzählige Objekt.

Eine Mausbewegung blendet die beiden Pfeile ein. Nach 1,2 Sekunden ohne Mausbewegung verblassen sie innerhalb von 0,3 Sekunden. Über die Pfeile lassen sich die linke und die rechte Seitenleiste während einer Map einzeln einklappen und wieder öffnen. Spuren, Noten und Trefferziele nutzen den frei werdenden Platz. Die Auswahl gilt auch für die nächsten Maps. Die beiden Seitenleisten verwenden die Grafiken aus Piano Prisma mit den dynamischen lazer-HUD-Komponenten für Song, Spielzeit, Gesundheit, Score, Genauigkeit, Combo und Trefferstatistik. Die aktiven Mods erscheinen als Symbole unter der Tastenanzahl in der linken Seitenleiste.

## Lokaler Score-Server und Top 50

Starte den Server mit Python 3.11 oder neuer im Projektstamm und lasse das Terminal beim Spielen offen.

```sh
python3 server/piano_server.py
```

Der Server lauscht auf `127.0.0.1:42780` und legt die SQLite-Datenbank unter `~/.local/share/Osu-Piano/scores.sqlite3` an. Mit `--database /pfad/scores.sqlite3` kannst du einen anderen Speicherort wählen. Für diesen lokalen Server starte lazer mit der Umgebungsvariablen `OSU_PIANO_SERVER_URL=http://127.0.0.1:42780/v1/`. Zum Beenden drücke Strg+C. Scores und Replays bleiben beim Neustart erhalten.

- **Spielen und hochladen.** Bei aktiver lazer-Anmeldung sendet ein bestandener Piano-Durchlauf Spielername, Ergebnis, Replay und die Chartdatei der gespielten Schwierigkeit mit Noten, Timing und Metadaten. Audio und Grafiken bleiben lokal. Der Server prüft den SHA-256-Hash der Chartdatei und speichert sie einmal pro Map-Version komprimiert in SQLite. Fehlt die Datei oder ist sie größer als 16 MiB, wird nur der Score mit Replay übertragen. Autoplay, Stop Motion und angesehene Replays bleiben lokal. Ist der Server aus, speichert das Ruleset neue Scores unter `Osu-Piano/pending-scores` im lokalen Anwendungsdaten-Verzeichnis. Der nächste bestandene Durchlauf oder das Laden des Song-Rankings versucht den Upload erneut.
- **Rangliste und Wiedergabe.** Wähle eine Schwierigkeit in der Songauswahl. Öffne in der Songansicht **Ranking → Scope** und wähle **Global**, **Country**, **Friends** oder **Team**. Die Option **Selected Mods** filtert vor der Auswahl der Top 50. Die Liste zeigt die 50 höchsten Scores dieser Beatmap-Version, bei gleicher Punktzahl entscheidet die Genauigkeit. Klicke auf einen Eintrag mit gespeichertem Replay, um ihn im lazer-Player anzusehen. Bei konvertierten Maps verwendet die Wiedergabe die aufgezeichnete Tonbelegung.
- **Friends und Team.** Beide Ansichten verwenden die Scores auf deinem lokalen Piano-Server. Angemeldet siehst du unter Friends deine eigenen Scores und die deiner osu!-Freunde. Team verwendet die zuletzt von den angemeldeten Piano-Clients gemeldete osu!-Teamzugehörigkeit. Die Freundes-IDs werden nur für die jeweilige Abfrage verwendet.
- **Profilkarte.** Klicke oben auf deinen Benutzernamen. Im Piano-Modus lädt lazer Global Ranking und Country Ranking vom Piano-Server. Öffne die große Spielerinfo und wähle oben rechts die Klaviatur. Die Piano-Ansicht zeigt Global- und Landesrang, PP, Ranked Score (bester Score je gewerteter Schwierigkeit), mittlere Genauigkeit, Anzahl eingereichter Spiele, Gesamtscore, erfolgreiche Treffer, Treffer pro Spiel und höchste Combo. Ein Klick auf ein anderes Modus-Symbol öffnet wieder dessen osu!-Statistiken. Für die Platzierung zählt die Summe deiner jeweils besten PP pro Beatmap-Version. Bei gleicher PP-Summe teilen sich Spieler den Rang. Das Land stammt aus dem angemeldeten osu!-Konto. Beim ersten Start mit dieser Version aktualisiert der Server die vorhandene Datenbank. Bereits gespeicherte Scores zählen sofort, auch mit 0 PP.
- **PP.** Der Client ermittelt die Sterne mit dem Piano-Schwierigkeitsrechner für die gespielte Belegung und Mods. Easy halbiert die Basis-PP, No Fail multipliziert sie mit 0,75. Hard Rock, No Release, geänderte Extra-Leben bei Easy und ein eigenes Tempo bei Double Time oder Half Time ergeben 0 PP. Bei regulärem Tempo fließt die Geschwindigkeit über die Sterne ein. Der Server gewichtet die Mania-Basis-PP nach der in der Songauswahl angezeigten Tastenzahl (z. B. 25K), auch wenn nur wenige Spuren Noten enthalten. Unter 21 Tasten gibt es 0 PP, ab 21 Tasten steigt der Faktor linear von 80 % (21K) auf 100 % (88K). Native Piano-Schwierigkeiten starten als Unranked und geben erst nach Freigabe durch den Serverbetreiber PP. Bei nativen Charts gilt die Spaltenzahl der Schwierigkeit einschließlich angezeigter Wheel-Spuren, bei Konvertierungen die Breite des beim Spielen verwendeten Piano-Profils. Umbenannte native Charts mit denselben Noten, Haltezeiten und Schwierigkeitseinstellungen teilen sich den besten PP-Beitrag. Die Scorelisten bleiben pro Datei getrennt. Konvertierungen aus osu! und Mania erhalten 75 % der nach Tastenzahl gewichteten PP, wenn ihre eingereichte Quelldatei den Status Ranked oder Loved hat. Die erste eindeutige Clientmeldung für eine bekannte konvertierte Dateiversion setzt den Status. Bereits gespeicherte Statusangaben bleiben erhalten. Ein Widerspruch erzeugt eine Warnung im Admin-Dashboard. Nach Bestätigung werden die PP aller Scores dieser Revision neu berechnet. Unbekannter oder lokal modifizierter Status liefert keine Meldung. Beim Upgrade berechnet der Server vorhandene PP mit der angezeigten Tastenzahl neu und berücksichtigt den Ranked-Status. Scores bleiben erhalten. Sterne und Ergebnis liefert der Client.
- **Updates.** In den Piano-Einstellungen sucht **Check for updates** nach einer neuen Version. Standardmäßig gilt Stable. **Include Piano beta releases** schaltet Vorabversionen frei. Erst ein Klick auf **Download update** lädt die DLL aus dem offiziellen GitHub-Release von `SSchwarberg/Osu-Piano`. Piano prüft den von GitHub über HTTPS gelieferten SHA-256-Wert, Größe, Assembly-Namen und Version. Es tauscht ausschließlich die installierte `rulesets/osu.Game.Rulesets.Piano.dll` atomar aus. Der laufende Prozess spielt mit der alten Version weiter. Zur Wiederherstellung osu! schließen und die Datei `osu.Game.Rulesets.Piano.dll.previous` an die Stelle der DLL kopieren.
- **Releases veröffentlichen.** Beim Build z. B. `-p:Version=1.2.3` oder `-p:Version=1.2.3-beta.2` setzen. Den entsprechenden Tag (z. B. `v1.2.3-beta.2`) veröffentlichen, Vorabversionen auf GitHub als Prerelease markieren und die einzelne DLL anhängen. ZIPs sind zusätzlich als manueller Download möglich. Der Server liefert Stable unter `GET /v1/releases/latest`, Beta einschließlich neuerer stabiler Versionen unter `GET /v1/releases/latest?channel=beta` und die öffentliche Liste unter `GET /v1/releases`.

### Score-Uploads mit osu!-Konto

Die normale Anmeldung in lazer genügt. Das Ruleset sendet Scores nur für die aktive osu!-Konto-ID. Der Server vertraut der vom Client gemeldeten Identität. Ein modifizierter Client kann eine fremde ID angeben. Die Upload-Sperre gilt für die gemeldete ID, auch nach einem Namenswechsel.

Abgemeldete Spiele werden nicht für den Upload vorgemerkt. Die neue Warteschlange trennt Server und Konto. Ältere, ungebundene Warteschlangendateien bleiben lokal, da ihre Kontozugehörigkeit beim Spielen nicht nachgewiesen wurde. Bereits gespeicherte Scores bleiben in der Rangliste.

### Moderation im Admin-Dashboard

**Score library** zählt gespeicherte Scores, bekannte Nutzer (einschließlich Nutzern ohne Scores) und tatsächlich vorhandene Replays. Je Beatmap-Version werden höchstens die Replays der globalen Top 50 aufbewahrt. Die Migration entfernt beim ersten Start die übrigen Replaydaten. Niedrigere Scores zählen weiter für Profile, Länder- und Tastengruppen. Rückt nach einer Löschung ein bereits verworfenes Replay in die Top 50 auf, ist die Wiedergabe erst bei einer identischen erneuten Übertragung möglich.

Unter **Score-only uploads** stehen Dateiversionen mit gespeicherten Scores außerhalb des nativen Katalogs. Die Ansicht zeigt zehn Einträge pro Seite. **Exclude from review** legt den Eintrag zur Seite, **Blacklist** sperrt weitere Einreichungen für diese Revision. Beide Aktionen lassen sich im Statusfilter rückgängig machen. **Delete scores** löscht Scores und Replays der Revision und berechnet die betroffenen Medaillen neu. Eine bestehende Sperre bleibt dabei wirksam.

Der Client prüft vor dem Upload die Freigabe der Dateiversion. Öffentliche native Maps dürfen auch als Unranked Scores erhalten. Unbekannte oder deaktivierte native Maps sowie nicht eingereichte Konvertierungen und Konvertierungen ohne Ranked- oder Loved-Status bleiben lokal. Die Online-Rangliste zeigt für gesperrte Maps den normalen Beatmap-Hinweis von lazer. Für eine bisher unbekannte Konvertierung benötigt der Server die Quelldatei und die Statusmeldung des Clients.

Unter **Player moderation** ein Konto suchen und **Manage** wählen. Die Score-Tabelle zeigt pro Schwierigkeit den Versuch mit den höchsten vergebenen PP, bei Gleichstand den mit dem höchsten Score. Ein Klick auf eine Spaltenüberschrift sortiert die gesamte Trefferliste, ein weiterer kehrt die Reihenfolge um. **Purge** löscht den gewählten Score einschließlich Replay, **Purge all scores** alle bisherigen Scores des Kontos. Der Server berechnet Medaillen aus den verbleibenden Scores und unterbindet erneute Uploads der gelöschten Score-IDs. Neue Spiele können weiter hochgeladen werden. **Save changes** im Alias-Formular ersetzt den öffentlichen Namen auch bei künftigen Scores, Profilabfragen und Replay-Antworten. Ein leeres Alias-Feld oder der eigene Kontoname stellt den ursprünglichen Namen wieder her. **Custom name color** legt die Farbe des öffentlichen Namens für die Ranglisten fest. Die private Zuordnung bleibt für die Administration erhalten. Bestehende Datenbanksicherungen haben ihren eigenen Aufbewahrungszeitraum.

Unter **Converted map status warnings** stehen die gespeicherte Einstufung, die abweichende Meldung, Konto und Anzahl der betroffenen Einreichungen. **Accept change** übernimmt den gemeldeten Status für diese Dateiversion; **Keep status** schließt die Meldung dieses Kontos. In **Player moderation** zählt **Disputed revisions** unterschiedliche gemeldete Dateiversionen einschließlich geprüfter Fälle. **Block uploads** sperrt neue Score-Einreichungen für die vom Client gemeldete osu!-ID. **Unblock uploads** hebt die Sperre auf. Eine Warnung löst keine automatische Sperre aus.

Unter **Native maps** die einzelne native Schwierigkeitsdatei (z. B. `.osu`, maximal 16 MiB) hochladen. **Replace** wertet die ausgewählte neue .osu-Datei und nimmt die Wertung der bisherigen Revision zurück. Das ursprüngliche OSZ bleibt unverändert. **Rank** und **Unrank** ändern die Freigabe der einzelnen Revision. Die Scorehistorie bleibt erhalten. Der Server berechnet die PP bei jeder Statusänderung neu. Der Statusfilter zeigt alle, nur gewertete oder nur ungewertete Schwierigkeiten.

In der Beatmapzeile stehen Rangstatus und Sichtbarkeit, bei gemischten Sets mit der jeweiligen Anzahl. Unter **Entire beatmapset** ändern das Stern- und das Augensymbol alle zugehörigen Schwierigkeiten gemeinsam. Der Papierkorb löscht das gesamte Set aus dem Katalog.

Beim Download im Piano-Songbrowser fordert der Server fehlende No-Mod-Sterne beim ersten verfügbaren Client an. Dieser meldet sie nach dem Import. Bei einem abgebrochenen Download oder einer fehlenden Meldung kann ein späterer Download nach 30 Minuten übernehmen.

Das Symbol **Deactivate** in den aufgeklappten Beatmapdetails blendet die Schwierigkeit auf der Website und im Songbrowser aus. **Activate** schaltet sie wieder frei. **Delete** entfernt den Katalogeintrag und den Download und nimmt die Wertung für diese Revision zurück. Andere Schwierigkeiten eines betroffenen Packs bleiben einzeln verfügbar. **Downloads** zählt ab diesem Update jede vollständig gesendete Datei, bei Packs einmal je enthaltener Schwierigkeit. **Scoring players** summiert die Spielerzahlen aller Schwierigkeiten eines Beatmapsets. Fünf Scores eines Spielers auf drei Schwierigkeiten zählen als drei.

Nach einem übermittelten Score auf einer öffentlichen nativen Schwierigkeit erscheinen im Ergebnisbildschirm **Upvote** und **Downvote**. Beim erneuten Öffnen des Ergebnisses lässt sich die Stimme wechseln. Pro gemeldeter osu!-Konto-ID und exakter Dateiversion zählt eine Stimme. Die öffentliche Liste zeigt beide Summen.

Im öffentlichen Tab **Native maps** unter `/maps` lassen sich veröffentlichte Revisionen nach Titel, Künstler, Rangstatus und Sternen filtern. Die Sternwertung stammt aus einem Spiel ohne Mods. Ohne solche Daten erscheint **Unrated**. Die heruntergeladene .osz enthält die exakt gewertete Schwierigkeit. Bei bereits freigegebenen MusicXML-Importen mit WAV-Begleitung erzeugt der Server beim ersten Start eine hörbare Vorschau aus den gespeicherten Noten. Die Originalmedien können im Admin-Menü **Native maps** über das Mediensymbol der Schwierigkeit zugeordnet werden. Für große Archive oder ganze Packs auf dem Server:

```sh
python3 server/piano_server.py --attach-osz "Beispiel.osz"
```

Die Zuordnung prüft den SHA-256 jeder Schwierigkeit. Native Formate mit externer Begleitaufnahme zeigen **Media pending**, bis ein passendes Paket vorliegt. Beim Entzug des Ranked-Status endet auch die Freigabe des Downloads.

### Songpacks im Spiel veröffentlichen

Der Songbrowser liest beim Öffnen und bei **Refresh song list** den Katalog unter `/v1/song-packs`. Unter **Native maps → Upload** eine native Schwierigkeit (.osu) oder ein vollständiges OSZ bis 1 GiB auswählen. Der Upload ist standardmäßig **Unranked**. Mit **Ranked** werden alle enthaltenen Schwierigkeiten für PP freigegeben. Der Songbrowser zeigt das Paket in beiden Fällen einmal an. Bei einer einzelnen .osu ohne rekonstruierbare Audiodaten lässt sich das Original-OSZ später über das Mediensymbol ergänzen. Bei HTTP 404 auf `/admin/package` nutzt das Dashboard `/admin/data` für denselben Upload. Alternativ vollständige native Piano-Packs als `.osz` in den Ordner `song-packs/` neben der Serverdatenbank hochladen. Alternativ wählt `--song-packs VERZEICHNIS` einen bestehenden Upload-Ordner. Große Uploads zunächst mit der Endung `.part` übertragen und nach Abschluss in `.osz` umbenennen. Titel, Schwierigkeiten und Tastenzahlen stammen aus den Charts. Neue, ersetzte oder entfernte Packs erscheinen beim nächsten Abruf. Bereits angehängte Originalpakete freigegebener Einzelcharts sind ebenfalls im Katalog.

### Native Schwierigkeiten als Ranked freigeben

Im Projektstamm mit derselben Datenbank wie beim Serverstart ausführen. Bei einem eigenen Speicherort zusätzlich `--database /pfad/scores.sqlite3` angeben. Die Liste zeigt SHA-256, Status und die vorhandenen Metadaten jeder hochgeladenen nativen Schwierigkeit.

```sh
python3 server/piano_server.py --list-native
python3 server/piano_server.py --rank-native SHA256
python3 server/piano_server.py --unrank-native SHA256
```

Ersetze `SHA256` durch den Hash aus der Liste. Zur Freigabe vor dem ersten Score akzeptiert `--rank-native` auch den Pfad zur geprüften, importierten Piano-Chartdatei der Schwierigkeit. Die Freigabe gilt für genau diese Dateiversion. Änderungen an Noten oder Metadaten ergeben einen neuen Hash. Freigabe und Rücknahme aktualisieren auch alle bisherigen Scores dieser Version und wirken ohne Neustart.

## Live zuschauen

Beim Solospiel zeigt die Spielerkarte in lazer beispielsweise **Playing 25K osu!Piano**. Die Zahl entspricht der gespielten Klaviatur. Diese Anzeige sehen auch Spieler mit unverändertem lazer.

Die DLL verwendet für Ranglisten und Live-Zuschauen standardmäßig `https://osu-piano.org/v1/`. Für eine andere API-Adresse setze vor dem Start von lazer `OSU_PIANO_SERVER_URL`.

Beide Spieler brauchen die aktualisierte Piano-DLL. Der Zuschauer braucht außerdem dieselbe Beatmap-Version einschließlich Audio. Öffne die Spielerkarte, wähle **Spectate player** und dann **Watch 25K osu!Piano live**. Die Wiedergabe beginnt etwa fünf Sekunden hinter dem Spieler. Bei fehlender Map zeigt der Button einen Hinweis. Der Server puffert Tastenzustände und Spielstand kurzzeitig im Arbeitsspeicher. Beim manuellen Solospiel mit Status **Online** öffnet die DLL erst dann eine Piano-Livesitzung, wenn lazer einen Zuschauer meldet. Spieler und Zuschauer übertragen bzw. lesen Replaydaten im Abstand von 1,5 Sekunden. Verlässt der letzte Zuschauer die Sitzung, endet die Übertragung. Für Live-Sitzungen meldet der Client die Spieleridentität selbst.

## Website und Admin-Dashboard

Lokal öffnet `http://127.0.0.1:42780/rankings` die öffentliche PP-Rangliste. Die Filter für Land und Tastengruppe lassen sich kombinieren und als URL teilen. Für native Charts gilt die Spaltenzahl, bei Konvertierungen das gespielte Piano-Profil. Innerhalb der Auswahl zählt der beste PP-Wert je Spieler und Chart-Identität. Die Seite zeigt jeweils 50 Spieler.

Für den ersten Zugriff auf `http://127.0.0.1:42780/admin` vor dem Serverstart die Umgebungsvariable `PIANO_ADMIN_PASSWORD` setzen. Der Benutzername lautet `admin`. Unter **Admin access** lässt sich das Passwort ändern. Danach verwendet der Server den in der Datenbank gespeicherten Passwort-Hash. Ohne eingerichtetes Passwort bleibt das Dashboard gesperrt.

Optional liest **Backups** eine lokale JSON-Datei aus dem Pfad in `PIANO_BACKUP_REPORT`. Der Bericht enthält `checked`, `lastUpload` und eine Liste `runs` mit `start`, `duration`, `snapshot` und `result`. Zeitangaben sind in Sekunden, Zeitpunkte als Unix-Zeit angegeben.

## Tests

```sh
python3 -m unittest discover -s server
dotnet test lazer/osu.Game.Rulesets.Mania.Tests --filter "FullyQualifiedName~Piano|FullyQualifiedName~MidiKeyboardLayout|FullyQualifiedName~BmsonImport|FullyQualifiedName~MusicXmlImport|FullyQualifiedName~ProKeysImport"
```

## Lizenzen und Quellen

Der Projektcode steht unter der [MIT-Lizenz](LICENSE). Für osu! gilt die [Lizenz von ppy](patches/LICENCE). Die [FluidR3-Hinweise](lazer/osu.Game.Rulesets.Piano/Resources/Samples/Piano/FluidR3-LICENSE.txt) dokumentieren die Klavierklänge. Die [Importbeispiele](examples/piano-import/README.md) nennen ihre Vorlagen. Die Quellenangaben zum Vorschauvideo stehen in den Metadaten der MP4-Datei.
