using System.Globalization;
using AmwalECR.Example.Core.Ui;
using AmwalPay.Ecr;

namespace AmwalECR.Example.Core.Transaction;

/// <summary>
/// What the operator has entered, and what is wrong with it.
/// <para>
/// Which fields apply is decided by <see cref="EcrTransactionType"/>, so showing a
/// field and requiring it cannot disagree. Validation answers only "is this
/// complete enough to send" — whether the terminal will accept it needs the
/// payment backend, and only the terminal can ask.
/// </para>
/// </summary>
public sealed record TransactionFormState
{
    public const int MerchantReferenceMaxLength = 32;
    public const int ReceiptNumberMaxLength = 6;

    private const string WireDateFormat = "yyyyMMdd";
    private const string DisplayDateFormat = "dd MMM yyyy";

    public EcrTransactionType Type { get; init; } = EcrTransactionType.Sale;

    /// <summary>Raw keyed digits; the amount field renders them as 0.000.</summary>
    public string AmountDigits { get; init; } = "";

    public string ReceiptNumber { get; init; } = "";

    public string OriginalTerminalId { get; init; } = "";

    /// <summary>Date of the original transaction, defaulting to today.</summary>
    public DateTime OriginalDate { get; init; } = DateTime.Today;

    public bool UseOtherTerminal { get; init; }

    /// <summary>
    /// Look the transaction up by the reference this till named it with, rather
    /// than by the receipt number.
    /// <para>
    /// Offered for an inquiry only, and it is the case that matters most: after a
    /// sale whose answer never arrived there is no receipt number to type, because
    /// that number was in the answer.
    /// </para>
    /// </summary>
    public bool LookUpByReference { get; init; }

    public string OriginalReference { get; init; } = "";

    /// <summary>Optional reference for a new sale; blank lets the app generate one.</summary>
    public string MerchantReference { get; init; } = "";

    /// <summary>
    /// Rows of the sale's custom-field editor, as typed: labels untrimmed, blank
    /// rows included. <see cref="Validated"/> drops the blank rows and checks the rest.
    /// </summary>
    public IReadOnlyList<CustomFieldRow> CustomFieldRows { get; init; } = Array.Empty<CustomFieldRow>();

    /// <summary>
    /// The "Custom fields shown on" choice: one setting for all of the sale's
    /// custom fields. Null is "Default (card screen)": no <c>printAt</c> is sent.
    /// </summary>
    public EcrPrintAt? PrintAt { get; init; }

    /// <summary>
    /// Seconds the terminal keeps its result screen up, as typed. Blank leaves the
    /// terminal's own default (<see cref="EcrReceiptTimeout.DefaultSeconds"/>).
    /// </summary>
    public string ReceiptTimeoutText { get; init; } = "";

    public FormErrors Errors { get; init; } = new();

    public bool ShowOtherTerminalSwitch => Type.AllowsOtherTerminal();

    public bool ShowOriginalTerminal => Type.AllowsOtherTerminal() && UseOtherTerminal;

    /// <summary>Only an inquiry may look up by reference — see <see cref="LookUpByReference"/>.</summary>
    public bool ShowReferenceSwitch => Type == EcrTransactionType.Inquiry;

    /// <summary>Optional till reference for a new sale.</summary>
    public bool ShowMerchantReference => Type == EcrTransactionType.Sale;

    /// <summary>Lines the terminal prints on the receipt, for a sale only.</summary>
    public bool ShowCustomFields => Type == EcrTransactionType.Sale;

    /// <summary>Another row may be added while there are fewer than the SDK allows.</summary>
    public bool CanAddCustomField => CustomFieldRows.Count < EcrCustomField.MaxFields;

    /// <summary>
    /// Sale, void, refund and settlement end on a result screen the terminal puts
    /// away by itself; an inquiry does not.
    /// </summary>
    public bool ShowReceiptTimeout => EcrReceiptTimeout.AppliesTo(Type);

    public bool LooksUpByReference => ShowReferenceSwitch && LookUpByReference;

    /// <summary>The receipt number field gives way to the reference field.</summary>
    public bool ShowReceiptNumber => Type.RequiresOriginalStan() && !LooksUpByReference;

    /// <summary>
    /// A reference is unique in its own right, so the date is not needed to
    /// disambiguate it the way it is for a receipt number.
    /// </summary>
    public bool ShowOriginalDate => Type.RequiresOriginalDate() && !LooksUpByReference;

    /// <summary>The date in the format the terminal looks originals up by.</summary>
    public string OriginalDateOnWire => OriginalDate.ToString(WireDateFormat, CultureInfo.InvariantCulture);

    public string OriginalDateLabel => OriginalDate.ToString(DisplayDateFormat, CultureInfo.InvariantCulture);

    /// <summary>
    /// Validates and returns what to send, or the same state carrying the reasons
    /// it cannot be sent.
    /// </summary>
    public (TransactionFormState Form, TransactionRequest? Request) Validated(string terminalSerial)
    {
        var amount = AmountEntry.AmountOf(AmountDigits);

        string? amountError;
        if (!Type.RequiresAmount()) amountError = null;
        else if (amount == 0m) amountError = "Required field";
        else if (amount < AmountLimits.Min)
            amountError = $"minimum amount allowed is {AmountLimits.Formatted(AmountLimits.Min)}";
        else if (amount > AmountLimits.Max)
            amountError = $"maximum amount allowed is {AmountLimits.Formatted(AmountLimits.Max)}";
        else amountError = null;

        var receiptError = ShowReceiptNumber && string.IsNullOrWhiteSpace(ReceiptNumber)
            ? "Enter the receipt number of the transaction to act on"
            : null;
        var referenceError = LooksUpByReference && string.IsNullOrWhiteSpace(OriginalReference)
            ? "Enter the reference the transaction was sent with"
            : null;
        var merchantRefError = ShowMerchantReference ? MerchantReferenceError(MerchantReference) : null;
        var customFields = ShowCustomFields ? FilledCustomFields(CustomFieldRows) : new List<EcrCustomField>();
        var customFieldsError = ShowCustomFields ? CustomFieldsError(customFields) ?? PrintAtError(PrintAt) : null;
        var (receiptTimeout, receiptTimeoutError) = ShowReceiptTimeout
            ? ParseReceiptTimeout(ReceiptTimeoutText)
            : (null, null);
        var terminalError = ShowOriginalTerminal && string.IsNullOrWhiteSpace(OriginalTerminalId)
            ? "Enter the terminal the original was taken on"
            : null;

        var errors = new FormErrors(
            amountError, receiptError, terminalError, referenceError, merchantRefError, customFieldsError,
            receiptTimeoutError);
        if (errors.Any) return (this with { Errors = errors }, null);

        var request = new TransactionRequest
        {
            Type = Type,
            TerminalSerial = terminalSerial,
            Amount = Type.RequiresAmount() ? amount : null,
            ReceiptNumber = LooksUpByReference ? "" : ReceiptNumber,
            OriginalTerminalId = ShowOriginalTerminal ? OriginalTerminalId : "",
            TransactionDate = ShowOriginalDate ? OriginalDateOnWire : "",
            // By-reference inquiry: originalMerchantReference = what to look up;
            // merchantReference = this inquiry's own id (blank → SDK generates).
            // Never copy the original into merchantReference — that made both
            // wire fields the same and broke Hub correlation.
            OriginalReference = LooksUpByReference ? OriginalReference.Trim() : "",
            MerchantReference = LooksUpByReference
                ? ""
                : ShowMerchantReference ? MerchantReference.Trim() : "",
            CustomFields = customFields,
            // Only with fields: printAt travels inside customField, which no fields leaves out.
            PrintAt = customFields.Count == 0 ? null : PrintAt,
            ReceiptTimeout = receiptTimeout,
        };
        return (this with { Errors = new FormErrors() }, request);
    }

    /// <summary>
    /// The rows to send: a row with a blank label and an empty value is skipped,
    /// a label is trimmed, a value is sent as typed.
    /// </summary>
    public static List<EcrCustomField> FilledCustomFields(IReadOnlyList<CustomFieldRow> rows)
    {
        var fields = new List<EcrCustomField>();
        foreach (var row in rows)
        {
            if (string.IsNullOrWhiteSpace(row.Label) && string.IsNullOrEmpty(row.Value)) continue;
            fields.Add(new EcrCustomField(row.Label.Trim(), row.Value));
        }
        return fields;
    }

    /// <summary>
    /// The rules the SDK enforces (it throws <see cref="ArgumentException"/>),
    /// checked here so the operator is told which row to fix.
    /// </summary>
    public static string? CustomFieldsError(IReadOnlyList<EcrCustomField> fields)
    {
        if (fields.Count > EcrCustomField.MaxFields)
        {
            return $"At most {EcrCustomField.MaxFields} custom fields";
        }
        for (var i = 0; i < fields.Count; i++)
        {
            var row = i + 1;
            var label = fields[i].Label;
            var value = fields[i].Value;
            if (label.Length == 0) return $"Custom field {row}: enter a label";
            if (label.Length > EcrCustomField.MaxLabelLength)
            {
                return $"Custom field {row}: a label is at most {EcrCustomField.MaxLabelLength} characters";
            }
            if (value.Length > EcrCustomField.MaxValueLength)
            {
                return $"Custom field {row}: a value is at most {EcrCustomField.MaxValueLength} characters";
            }
            if (HasForbidden(label) || HasForbidden(value))
            {
                return $"Custom field {row}: no '&', '=', line breaks or tabs";
            }
        }
        return null;
    }

    /// <summary>The SDK's <c>printAt</c> rule: null or a defined <see cref="EcrPrintAt"/>.</summary>
    public static string? PrintAtError(EcrPrintAt? printAt) =>
        printAt is EcrPrintAt value && !Enum.IsDefined(value)
            ? "Show the custom fields on the card screen, the receipt or both"
            : null;

    /// <summary>
    /// Blank is "the terminal's default"; otherwise digits only, a whole number of
    /// seconds from <see cref="EcrReceiptTimeout.MinSeconds"/> to
    /// <see cref="EcrReceiptTimeout.MaxSeconds"/> — the same rule the SDK and the
    /// terminal enforce.
    /// </summary>
    public static (int? Seconds, string? Error) ParseReceiptTimeout(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0) return (null, null);
        var range = $"Enter whole seconds from {EcrReceiptTimeout.MinSeconds} to {EcrReceiptTimeout.MaxSeconds}";
        if (!trimmed.All(c => c is >= '0' and <= '9')) return (null, range);
        if (!int.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)) return (null, range);
        if (seconds < EcrReceiptTimeout.MinSeconds || seconds > EcrReceiptTimeout.MaxSeconds) return (null, range);
        return (seconds, null);
    }

    private static bool HasForbidden(string text) =>
        text.Any(c => c is '&' or '=' || c < (char)0x20 || c == (char)0x7F);

    /// <summary>The same rule the SDK enforces, so the operator hears it before sending.</summary>
    public static string? MerchantReferenceError(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length == 0) return null;
        if (trimmed.Length > MerchantReferenceMaxLength)
        {
            return $"A merchant reference is at most {MerchantReferenceMaxLength} characters";
        }
        // 0x21..0x7E is printable ASCII with the space left out.
        if (trimmed.Any(c => c == ' ' || c == '&' || c == '=' || c < 0x21 || c > 0x7E))
        {
            return "Use printable ASCII without spaces, '&' or '='";
        }
        return null;
    }
}

public sealed record FormErrors(
    string? Amount = null,
    string? ReceiptNumber = null,
    string? OriginalTerminalId = null,
    string? OriginalReference = null,
    string? MerchantReference = null,
    string? CustomFields = null,
    string? ReceiptTimeout = null)
{
    public bool Any =>
        Amount != null || ReceiptNumber != null || OriginalTerminalId != null
        || OriginalReference != null || MerchantReference != null || CustomFields != null
        || ReceiptTimeout != null;
}

/// <summary>One row of the custom-field editor, as typed.</summary>
public sealed record CustomFieldRow(string Label = "", string Value = "");

/// <summary>
/// One choice of the "Custom fields shown on" selector, which applies to all of a
/// sale's custom fields.
/// </summary>
public sealed record PrintAtOption(string Label, EcrPrintAt? Value)
{
    /// <summary>The choices, in the order the selector lists them; the first is the default.</summary>
    public static IReadOnlyList<PrintAtOption> All { get; } = new[]
    {
        new PrintAtOption("Default (card screen)", null),
        new PrintAtOption("Card screen", EcrPrintAt.CardScreen),
        new PrintAtOption("Receipt", EcrPrintAt.Receipt),
        new PrintAtOption("Both", EcrPrintAt.Both),
    };
}
