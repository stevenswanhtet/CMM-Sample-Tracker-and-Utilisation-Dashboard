# DT2 CMM Sample Tracker

A Windows desktop dashboard that reads QC-Calc's SQL Server database and shows, for each production day:

- **Daily samples**: a compact table per day with the fixture due and samples per rule (e.g. 5/6, with "+1 F2" when parts on the wrong fixture were left out), showing whether the required last-op samples were measured (by default 6 TMH from the OP30 machines and 6 CLH from the OP20 machines), which machines are missing, and any extra samples.
- **Machine field per rule**: each daily-sample rule can read machine + fixture from its own trace field (clutch uses `OP20`). Blank uses the default machine field.
- **Machine down**: in the day panel, *Machine down…* records a machine, fixture or line as down for that day. It is not required that day, shows as down, and is NA in the weekly report.
- **Not-measured warning**: a red banner lists any machine and fixture with no sample for 4 days in a row (change the number in *Settings › Daily samples*).
- **Fixture due each day**: the last-op fixture alternates daily (F1 on 15/12/2026, then F2, F1 …). Parts on the wrong fixture for their MC_DATE are not counted as samples and are noted on the day. Change the rotation in *Settings › Daily samples*, or with *Change fixture from this day…* in the day panel. With the schedule off, a day mixing fixtures is flagged instead.
- **Bar chart**: samples measured per day for each daily-sample program (e.g. TMH and CLH) against the required count. Hover a day for details, click it to select it.
- **Masterpart**: whether the masterpart program you pick had its required runs: by default one in the morning (06:00-09:00, around 7am) and one any time in the night shift (19:00-07:00, around 7pm). The day shift runs 07:00-19:00 and the night shift 19:00-07:00. A 01:00 run counts for the night shift that started the evening before, and a 06:50 run is that morning's run. A day is only flagged once a window has closed without a run. Change the windows in *Settings › Masterpart*.
- **Samples tab**: every daily sample with its time run, shift, machine / fixture (one column) and DMC. *Programs…* picks which programs are listed (other programs and masterpart runs too); *Columns…* adds or removes trace field columns. Parts on the wrong fixture are listed with a note.
- **Other programs**: click a day to see which other programs ran and how many parts each. Only the programs your department uses are shown (pick them in Settings). The weekly report lists them per day too.
- **Settings password**: Settings asks for a password. Only a hash of it is stored. Change it in *Settings › General*.
- **CMM utilisation**: how busy the CMM was for the whole day, the day shift and the night shift, per day and by hour of the day, with idle time.
- **Night shift**: samples measured in the night shift or after midnight of their production date.

Days are grouped by the `MC_DATE` trace field. Parts with no `MC_DATE` (such as masterpart runs) use their measure date.

## Getting the app

Download `CmmSampleTracker.exe` from the latest **Build** run on the Actions tab (artifact `CmmSampleTracker-win-x64`), or build it yourself:

```
dotnet publish src/CmmTracker.App -c Release -r win-x64 -o publish
```

It is one self-contained exe: nothing else needs installing. It opens with demo data so you can look around before connecting.

## First-time setup (Settings)

1. **Connection**: untick *Use demo data*, enter the SQL Server, database, SQL login and password, then press *Test connection*. The password is stored encrypted for your Windows user. Use a login with read-only access; the app only runs `SELECT` queries (with `NOLOCK`, so it never blocks QC-Calc).
2. **Trace fields**: press *Load names from database* and pick the trace fields for production date (`MC_DATE`), machine, fixture and DMC serial. If machine and fixture share one field (e.g. `30.1 F1`), tick *Machine and fixture are in this one field*; the fixture is found with the pattern `F\d+` and the rest is the machine. Under *Extra trace fields*, pick any others from the database (or type a name and press *Add*); they show as extra columns on the Samples tab and in the export.
3. **Daily samples**: one row per requirement. Press *Pick…* to choose the last-op program(s) from the database. *Pattern* is optional and also matches programs by name (`*TMH*OP30*`, `;` between several). *Machines* lists the expected machine names (`30.1, 30.2, …`) so missing machines are named; leave it blank to just count one sample per different machine.
4. **Masterpart**: press *Load programs* and tick the masterpart program (one).
5. **Programs & CMM**: programs whose name matches a pattern (default `MHEV*`) are picked up automatically; add any others by hand. Then set the day and night shift start hours, and the CMM cycle time (minutes per part, with per-program overrides) used to estimate utilisation.
6. **General**: days shown on open, auto refresh interval, and how many extra days of parts to fetch around the range.

## How utilisation is estimated

QC-Calc stores when each part's results were saved, not when the CMM started measuring it. Each part is counted as busy for its program's cycle time plus load/unload time (default 5 minutes) before that moment, never overlapping the part before (there is one CMM). Busy time is then split into day and night shifts. A day runs from the day shift start to the same time next morning, and today only counts the hours so far.

Settings are saved to `%AppData%\CmmSampleTracker\settings.json`. Put a `settings.json` next to the exe to use that one instead (handy for sharing one setup across PCs; the password then has to be entered on each PC).

## Day status

| Status | Meaning |
| --- | --- |
| OK | Every rule has its required samples, every masterpart program ran, one fixture per rule |
| Check | Samples and masterpart complete, but fixtures were mixed |
| Missing | A sample or a masterpart run is missing |
| In progress | Today, not complete yet |

## Weekly report

*Weekly report…* creates an Excel sheet for a chosen week (Monday to Sunday) titled "DT2 CMM Samples Tracker", laid out like the hand-made tracker: one table per daily-sample rule (Transmission SC, Clutch SC, Metz Short) with a row per machine and fixture and a column per day. Due samples show a green tick when measured and a pink cross when not; the other fixture's days stay blank. It also lists the masterpart runs (morning and night, with times), the other programs run each day with part counts, CMM utilisation per day and notes on any missing samples. Mark NA days and parts awaiting measurement by hand in Excel.

## Export

*Export…* writes four CSV files that open in Excel: the daily summary, every sample, programs run per day, and CMM utilisation.

## How the data is read

```
part (measure_date, deleted_flag)
  -> qcc_file (qcc_file_desc = program name)
  -> part_factor -> factor (factor_desc = trace field name)
```

Parts are fetched by `measure_date` for the chosen range plus padding days, then grouped by `MC_DATE`.

## Project layout

- `src/CmmTracker.Core`: data access, settings, and the daily analysis (no UI, unit tested)
- `src/CmmTracker.App`: the WPF app
- `tests/CmmTracker.Core.Tests`: tests for the sampling rules

## Screenshots

`CmmSampleTracker.exe --screenshots <folder>` opens the app with demo data, saves each tab and the settings pages as PNG files in the folder, and closes. Saved settings are not changed. The GitHub build runs this and uploads the images as the `screenshots` artifact; a manual run of the Build workflow also saves them to `docs/screenshots`.
