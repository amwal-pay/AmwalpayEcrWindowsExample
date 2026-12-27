# Amwal ECR - Windows (WPF) sample

A working till for Windows built on the C# `AmwalPay.Ecr` SDK: register terminals, key an
amount, pick a terminal, run a sale, void, refund, inquiry, or settlement, and read the result.
On Web Service it can also check whether the terminal is reachable. It is meant to be read as
much as run.

- How it is built (layering, state machine, payment-safety rules, extension recipes):
  [docs/implementation.md](docs/implementation.md)
- Copy-paste SDK code for Wi-Fi, USB cable, and Web Service: [docs/operation-examples.md](docs/operation-examples.md)
- The ASP.NET Core front end on the same Core library: [../AmwalECR-Web-Example](../AmwalECR-Web-Example/README.md)

## Run it

Needs Windows 10 1809+ or Windows 11 and the .NET 8 SDK. From this folder:

```powershell
dotnet run --project src/AmwalECR.Example -p:EcrSdkDependency=project
```

or open `AmwalECR-Example.sln` in Visual Studio 2022 (17.8+) with
`EcrSdkDependency=project` set (see below) and press F5.

### Choosing how the build gets the SDK

`Directory.Build.props` selects the SDK through `EcrSdkDependency`:

| Value             | Resolves                                                                                                                                                         |
| ----------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `nuget` (default) | `AmwalPay.Ecr` `$(EcrSdkVersion)` (default `1.0.1`) from nuget.org                                                                                               |
| `project`         | `..\..\AmwalECR-Windows\src\AmwalPay.Ecr\AmwalPay.Ecr.csproj`, a sibling checkout of the SDK; override with `-p:EcrSdkProjectPath=<path to AmwalPay.Ecr.csproj>` |

**Use `project`.** The samples open a USB cable with `SerialEcrChannel`, settle with
`SettlementAsync`, check the Hub with `CheckReachabilityAsync`, send custom fields
with `EcrCustomField` and `EcrPrintAt`, and set how long the terminal shows its result with `receiptTimeout`.
Those members are in the
SDK checkout and not in the published packages, so a default (`nuget`) build fails.

```powershell
git clone https://github.com/amwal-pay/AmwalpayEcrWindows ..\..\AmwalECR-Windows   # next to the repo folder
dotnet build AmwalECR-Example.sln -p:EcrSdkDependency=project
```

When a published package includes settlement, reachability, and `SerialEcrChannel`,
`dotnet build AmwalECR-Example.NuGet.slnf` builds without a checkout (the `.slnf` leaves the SDK
project out; the full `.sln` lists it). Only `AmwalECR.Example.Core`
references the SDK; the app, the tests and the web sample receive it through Core. After
switching modes, restore again (Core's `obj` is shared). Any value other than `project` or
`nuget`, or a `project` checkout that is missing, fails the build with an explicit message.

### Building off Windows

The tests and Core need only the .NET 8 SDK, on any OS. The WPF project also compiles on
macOS/Linux (`EnableWindowsTargeting` is on) but only with an SDK that ships the Windows Desktop
targets, such as the .NET 10 SDK; Homebrew's .NET 8 SDK fails with `MSB4019`. It cannot run
there. To see it from a Mac use the Windows VM route in [tools/vm/README.md](tools/vm/README.md).

## Configure it

Amwal issues **two different signing secrets**, set once on the **Terminals** screen (not on the
terminal form):

| Settings card                                                                   | Used for                      |
| ------------------------------------------------------------------------------- | ----------------------------- |
| Wi-Fi secure hash key                                                     | Wi-Fi and USB cable terminals |
| Web Service: environment (`SIT` / `UAT` / `PROD`) + Web Service secure hash key | Web Service terminals         |

| Add/Edit terminal | Fields (no key)                                                |
| ----------------- | -------------------------------------------------------------- |
| Wi-Fi             | name, serial, IP, port (blank = 9100)                          |
| USB cable         | name, serial, USB device (MediaTek USB VCOM, 115200 8N1). Windows assigns the COM port from the device serial |
| Web Service       | name, serial, merchant ID, terminal ID (numeric)               |

A key must be an even-length hex string of at least 16 characters; it is trimmed, checked with
`EcrConfig.IsValidSecureHashKey`, saved as you type and encrypted with Windows DPAPI.

On the Transaction screen the **config card** shows the transport, connection and key status of
the selected terminal and lists anything the SDK plan says is missing; **Start** stays disabled
until the plan is ready.

Data lives in `%APPDATA%\AmwalECR-Example\`: `terminals.json` and `settings.dat` (environment and
both keys, encrypted for the current Windows user; settings saved by another user cannot be read
back and the app says so).

### Wi-Fi

The PC and terminal must be on the same network (profile **Private**). The terminal shows its IP
beneath the card logos on its idle screen. Check the route with
`Test-NetConnection 192.168.1.50 -Port 9100`.

### Web Service

The till calls the Amwal Hub over HTTPS (`ecrMode: 4`), not the terminal's IP. There is no fake
Hub; you need credentials from Amwal. In the app:

1. **Terminals** -> Web Service card: pick the environment and paste the **Web Service** key
   (not the Wi-Fi key).
2. **Add terminal** -> mode Web Service: serial, merchant ID, terminal ID.
3. **Transaction** -> select it. The config card must read `HTTPS Web Service (JSON HMAC)` and
   _configured_. Blockers it names include a missing or non-numeric ID and
   `Web Service secure hash key is not configured`.
4. **Check reachability** asks the Hub (`/Ecr/CheckReachability`) and shows the answer. A sale
   does not run that check. Start a sale when you are ready to take a payment.

Hub hosts come from the SDK's environment setting. SDK checklist:
[integration guide, initialization](https://github.com/amwal-pay/AmwalpayEcrWindows/blob/main/docs/integration-guide.md#initialization-process).

## What it demonstrates

**Operations.** Sale, void, refund, and inquiry. Settlement is a separate **Manual settlement**
button, not a form type. The form follows the SDK's `EcrTransactionType` flags, so what is shown
and what is required cannot disagree:

|         | Amount                         | Receipt number | Date | Merchant reference      |
| ------- | ------------------------------ | -------------- | ---- | ----------------------- |
| Sale    | yes                            |                |      | optional                |
| Void    | dimmed (the terminal knows it) | yes            |      |                         |
| Refund  | yes                            | yes            | yes  |                         |
| Inquiry | dimmed                         | yes            | yes  | or look up by reference |

Void, refund and inquiry also offer **Different terminal** (original taken elsewhere; its ID is
then required; ignored on Web Service). Date defaults to today, cannot be in the future and goes
on the wire as `yyyyMMdd`. A sale's merchant reference is optional, at most 32 printable ASCII
characters with no space, `&` or `=`; blank means the app generates one. Receipt number is up to
6 digits.

**Custom fields** (sale only). **+ Add field** adds a label/value row, up to 10; the terminal
shows them as `Label: Value`, in this order. One **Custom fields shown on** selector, for all the
rows, says where: **Default (card screen)** sends no `printAt` and the terminal shows them under
the amount on its card-reading screen; **Card screen** sends `printAt` 1 (the same place);
**Receipt** sends 2 and prints them just above the MERCHANT COPY / CUSTOMER COPY label; **Both**
sends 3. The SDK puts it inside `customField`, before the fields, and sends nothing when there are
no rows. A row with a blank
label and an empty value is skipped; a label is trimmed, a value is sent as typed. The form checks
the SDK's rules before sending (label 1 to 50 characters, labels may repeat, value up to 250, no
`&`, `=`, line break or tab) and names the row to fix. The rows are
cleared when the type changes and after a result.

**Result screen (seconds)** (sale, void, refund, and the **Manual settlement** button). How long
the terminal keeps its result up (approved, declined, or the settlement summary) before it goes
back to its idle screen: a whole number from 1 to 60, sent as `receiptTimeout`. Blank leaves the
terminal's own 15 seconds. The field takes digits only, and anything outside 1 to 60 is named
under it before anything is sent; the terminal itself refuses a bad value with response code
`30`. The value is kept between transactions and when the type changes. An inquiry has no result
screen, so the field is hidden and a settlement started while it is hidden uses the default.

**Amount entry** behaves like the terminal's: no decimal point is typed, digits shift in from
the right against three fixed decimals (`1` -> `0.001`, `1 2 3 4` -> `1.234`), backspace removes
one, Escape clears, the caret is pinned to the end. Bounds are `0.010` to `100000.000`
(`AmountLimits.cs`; on a real terminal the maximum comes from the server, so change it for your
deployment).

**Operation countdown and Cancel.** While waiting, the screen counts down the configured response
timeout (120 s Wi-Fi, 130 s Web Service). **Cancel** only stops waiting: a cancelled sale, void
or refund may still have reached the terminal, so it is reported as an unknown outcome with a
look-up, never as "cancelled". Cancelling an inquiry, or anything before the request is sent,
just returns to idle. Closing the window mid-transaction asks first and cancels nothing.

**Unknown outcomes.** These show as **Outcome unknown** (or **Not completed** when nothing was
sent), and the only follow-up offered is **Inquire by reference**, never a retry:

- `EcrResult.Failed` for a timeout or lost connection;
- `Declined` with `NO_RESPONSE` or `NextStep.InquireByMerchantReference` (the SDK reports these
  as `Failed`; the sample still handles them defensively);
- a stopped wait (Cancel).

If the SDK's automatic inquiry (`AutoInquireOnFailure`, Wi-Fi) finds the transaction, the result
shows it with a note that the answer was lost but the terminal knows it. An unreachable terminal
(the probe runs first, over Wi-Fi or the USB cable) means nothing was sent: the message says what to check and offers no
look-up.

**Inquiry.** By receipt number and date, or by reference (the form label is **Original merchant
reference**; the date and receipt fields are hidden and the inquiry's own `merchantReference` is
left blank so the SDK mints one). The headline is the _transaction's_ status: finding a declined
sale is a successful inquiry. A failed inquiry is a failure ("Not completed", or "Outcome
unknown" with the reference kept for another try), never "Not found". Inquiry reads only, so the
terminal answers it even mid-payment.

**Settlement.** **Manual settlement** asks for confirmation, then closes the current batch and
prints the settlement receipt. Wi-Fi and USB send `SETTLEMENT`. Web Service posts `/Ecr/settle`.
The dialog reads **Settled** (batch, net amount, and the sale, refund, void, pre-auth, and
capture totals), **Nothing to settle**, or **Not settled**. A lost answer is **Not completed**;
repeat the call. A batch that already closed answers **Nothing to settle** the next time.
Cancelling the wait returns to idle: settlement does not move money, so it is not an unknown
outcome. On Wi-Fi and USB, **Close receipt** on that result puts the settlement summary away.

**Check reachability.** Shown only for a Web Service terminal. It posts `/Ecr/CheckReachability`
and reports whether that Hub endpoint answers. It does not start a sale, and a sale does not
call it. Wi-Fi and USB still probe the link automatically before a sale; that probe does not
prove the terminal is idle.

**Close receipt.** A separate button on a completed sale, void, or refund result asks the terminal
to put its receipt away (Wi-Fi and USB `CLOSE_RECEIPT`; Web Service `/Ecr/closeReceipt`, using the
sale/void/refund merchant reference as `originalMerchantReference`). Dismissing the dialog does
not send it. On Web Service a settlement result does not carry that reference, so close receipt
there still needs the sale, void, or refund.

**E-receipt QR.** After an inquiry over Wi-Fi the dialog can fetch the transaction's e-receipt
and draw it as a QR code on the PC. Web Service has no receipt operation and the dialog says so.

**Debug output.** A collapsible panel (last 500 lines, Copy, Clear) shows what the SDK logs:
every request and answer, with masked card numbers, never a key. Treat copied logs as
transaction records.

## USB cable

Register the terminal as USB cable and choose the MediaTek USB VCOM device (115200 8N1). Windows assigns the COM port from that device's serial number, and the number can change when the USB socket changes. The till stores the serial and looks up the current COM port when a sale or settlement starts. The signing key is the Wi-Fi key. The terminal's virtual serial port has to be on, and the POS idle screen shows the USB serial Windows will see. Sale, void, refund, inquiry, e-receipt, close receipt, and settlement use the same session calls as Wi-Fi. Bluetooth and app-to-app are not offered.

## Testing without a terminal

The SDK repository's own `fake_pos_server.py` answers unsigned and cannot be used with this SDK.
[`tools/fake_pos_server_signed.py`](tools/fake_pos_server_signed.py) verifies the request
signature, echoes the nonce and signs its answers. It needs only Python 3:

```powershell
python tools/fake_pos_server_signed.py --key 0123456789ABCDEF0123456789ABCDEF --port 19100
```

**Use a port outside 9100-9199.** Dart/Flutter tooling listens in that range on developer
machines and can answer instead of your fake. `19100` is safe; real terminals stay on 9100.

1. In the app, **Terminals**: paste the same key as the Wi-Fi key.
2. **Add terminal**: any name and serial, mode Wi-Fi, IP `127.0.0.1`, port `19100`.
3. Transaction: key an amount, **Start transaction**.

| Flag                               | Answers with                                                                                                                            |
| ---------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------- |
| _(none)_                           | Approved sales, voids and refunds; inquiries find recorded transactions (or a fixed sample); receipts return a sample URL               |
| `--decline 51`                     | A decline with that code                                                                                                                |
| `--partial`                        | A partial approval (half of every sale)                                                                                                 |
| `--delay 3`                        | Waits first, to mimic card entry (try **Cancel**)                                                                                       |
| `--not-found`                      | Every inquiry answers 25 _not found_; receipts refuse                                                                                   |
| `--drop-sale`                      | Records the sale, then hangs up. The SDK's automatic inquiry finds it: the dialog shows the transaction with the _answer was lost_ note |
| `--drop-sale --drop-first-inquiry` | As above and the automatic inquiry is dropped too: **Outcome unknown**, then **Inquire by reference** finds it                          |
| `--host 127.0.0.1`                 | Listen on loopback only (default `0.0.0.0`)                                                                                             |
| a different key in the app         | _"The answer was not signed with this terminal's key"_, an unknown outcome                                                              |

The fake has no `CLOSE_RECEIPT` or `SETTLEMENT` handler. Check those actions against a real terminal.

## Build, test, publish

```bash
dotnet test tests/AmwalECR.Example.Tests -p:EcrSdkDependency=project   # 189 tests, any OS
dotnet build AmwalECR-Example.sln -p:EcrSdkDependency=project          # WPF compile check (Windows Desktop SDK)
python3 tools/check-xaml-bindings.py                                   # XAML binding guard, any OS
```

The tests cover amount entry, form validation, config resolution, storage, every outcome
classification, result wording and the whole flow against an in-process signed terminal. The
XAML guard catches the one crash a build cannot: a two-way binding onto a read-only property.
See [implementation.md, tests](docs/implementation.md#l-tests).

Publishing a self-contained executable: see the [root README](../README.md#windows-executables-for-testers).
For a non-developer run note, see [tools/START-HERE.txt](tools/START-HERE.txt).

## Known limits

- The window and view-models are not covered by automated tests; focus, IME, HiDPI and DPAPI on
  a real profile are checked by hand.
- No fake Hub and no loopback test for Web Service; only its result classification is tested.
- The amount maximum is a constant; no single-instance guard (two copies overwrite each other's
  terminal list); not localised (currency is OMR).

More in [implementation.md](docs/implementation.md#n-known-limitations).
