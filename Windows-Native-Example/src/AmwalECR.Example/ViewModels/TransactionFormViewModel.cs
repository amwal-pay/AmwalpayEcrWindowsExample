using System.Collections.ObjectModel;
using AmwalECR.Example.Core.Transaction;
using AmwalPay.Ecr;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AmwalECR.Example.ViewModels;

/// <summary>
/// Bindable face of <see cref="TransactionFormState"/>. All the rules — which
/// fields exist, what is required, what is valid — stay in that immutable record;
/// this only forwards edits into it and tells the view to re-read.
/// <para>
/// Editing a field clears that field's own error, so a stale message does not sit
/// next to a value that has since been fixed.
/// </para>
/// </summary>
public sealed class TransactionFormViewModel : ObservableObject
{
    private TransactionFormState _state = new();

    public TransactionFormViewModel()
    {
        AddCustomFieldCommand = new RelayCommand(AddCustomField, () => _state.CanAddCustomField);
        RemoveCustomFieldCommand = new RelayCommand<CustomFieldRowViewModel>(RemoveCustomField);
    }

    public TransactionFormState State => _state;

    /// <summary>Replaces the state and refreshes every binding: a type switch changes which fields exist.</summary>
    private void Set(TransactionFormState next)
    {
        _state = next;
        OnPropertyChanged(string.Empty);
    }

    public IReadOnlyList<EcrTransactionType> TypeOptions => EcrTransactionTypes.MenuOptions;

    public EcrTransactionType Type
    {
        get => _state.Type;
        // Switching type resets the choices that no longer apply, so a terminal id
        // or code left over cannot travel with the next one.
        set
        {
            if (value == _state.Type) return;
            CustomFields.Clear();
            Set(new TransactionFormState { Type = value });
        }
    }

    // Amount.

    public bool RequiresAmount => _state.Type.RequiresAmount();

    public string AmountDigits
    {
        get => _state.AmountDigits;
        set
        {
            if (value == _state.AmountDigits) return;
            Set(_state with { AmountDigits = value, Errors = _state.Errors with { Amount = null } });
        }
    }

    public string? AmountError => _state.Errors.Amount;

    public bool HasAmountError => AmountError != null;

    /// <summary>The explanation shown under a dimmed amount field; empty when the field is live.</summary>
    public string AmountHelp => _state.Type switch
    {
        _ when _state.Type.RequiresAmount() => "",
        EcrTransactionType.Inquiry => "An inquiry only reads; nothing is charged",
        _ => "Uses the original transaction's amount",
    };

    public bool HasAmountHelp => AmountHelp.Length != 0 && !HasAmountError;

    // Merchant reference (sale).

    public bool ShowMerchantReference => _state.ShowMerchantReference;

    public string MerchantReference
    {
        get => _state.MerchantReference;
        set
        {
            var next = Truncate(value);
            if (next == _state.MerchantReference) return;
            Set(_state with { MerchantReference = next, Errors = _state.Errors with { MerchantReference = null } });
        }
    }

    public string? MerchantReferenceError => _state.Errors.MerchantReference;

    public bool HasMerchantReferenceError => MerchantReferenceError != null;

    // Result screen time (sale, void, refund, settlement). Kept between transactions:
    // it is how this till wants the terminal to behave, not part of one sale.

    public bool ShowReceiptTimeout => _state.ShowReceiptTimeout;

    public string ReceiptTimeout
    {
        get => _state.ReceiptTimeoutText;
        set
        {
            var next = value.Length <= 2 ? value : value[..2];
            if (next == _state.ReceiptTimeoutText) return;
            Set(_state with { ReceiptTimeoutText = next, Errors = _state.Errors with { ReceiptTimeout = null } });
        }
    }

    public string? ReceiptTimeoutError => _state.Errors.ReceiptTimeout;

    public bool HasReceiptTimeoutError => ReceiptTimeoutError != null;

    /// <summary>
    /// The result-screen time for a settlement, which is started by its own button
    /// rather than the form. False, with the reason shown under the field, when what
    /// is typed is not 1 to 60. A field the form does not show (inquiry) is not used.
    /// </summary>
    public bool TryReceiptTimeoutForSettlement(out int? seconds)
    {
        seconds = null;
        if (!_state.ShowReceiptTimeout) return true;
        var (parsed, error) = TransactionFormState.ParseReceiptTimeout(_state.ReceiptTimeoutText);
        if (error != null)
        {
            Set(_state with { Errors = _state.Errors with { ReceiptTimeout = error } });
            return false;
        }
        seconds = parsed;
        return true;
    }

    // Custom fields (sale).
    //
    // The rows are a stable collection: Set() refreshes every binding, and a list
    // rebuilt on each keystroke would take the caret out of the box being typed in.

    public bool ShowCustomFields => _state.ShowCustomFields;

    public ObservableCollection<CustomFieldRowViewModel> CustomFields { get; } = new();

    public string CustomFieldsTitle => $"Custom fields ({CustomFields.Count}/{EcrCustomField.MaxFields})";

    public string? CustomFieldsError => _state.Errors.CustomFields;

    public bool HasCustomFieldsError => CustomFieldsError != null;

    /// <summary>The choices of the "Custom fields shown on" selector, the default first.</summary>
    public IReadOnlyList<PrintAtOption> PrintAtOptions => PrintAtOption.All;

    /// <summary>Where the terminal shows all the custom fields; one setting for the sale.</summary>
    public PrintAtOption PrintAt
    {
        get => PrintAtOption.All.FirstOrDefault(o => o.Value == _state.PrintAt) ?? PrintAtOption.All[0];
        set
        {
            var next = (value ?? PrintAtOption.All[0]).Value;
            if (next == _state.PrintAt) return;
            Set(_state with { PrintAt = next, Errors = _state.Errors with { CustomFields = null } });
        }
    }

    /// <summary>The selector only matters once there is a field to show.</summary>
    public bool HasCustomFields => CustomFields.Count > 0;

    public RelayCommand AddCustomFieldCommand { get; }

    public RelayCommand<CustomFieldRowViewModel> RemoveCustomFieldCommand { get; }

    private void AddCustomField()
    {
        if (!_state.CanAddCustomField) return;
        CustomFields.Add(new CustomFieldRowViewModel(SyncCustomFields));
        SyncCustomFields();
    }

    private void RemoveCustomField(CustomFieldRowViewModel? row)
    {
        if (row == null || !CustomFields.Remove(row)) return;
        SyncCustomFields();
    }

    /// <summary>Copies the rows into the state; an edit clears the fields' error.</summary>
    private void SyncCustomFields()
    {
        Set(_state with
        {
            CustomFieldRows = CustomFields.Select(r => new CustomFieldRow(r.Label, r.Value)).ToList(),
            Errors = _state.Errors with { CustomFields = null },
        });
        AddCustomFieldCommand.NotifyCanExecuteChanged();
    }

    // Inquiry: by reference.

    public bool ShowReferenceSwitch => _state.ShowReferenceSwitch;

    public bool LookUpByReference
    {
        get => _state.LookUpByReference;
        set
        {
            if (value == _state.LookUpByReference) return;
            Set(_state with
            {
                LookUpByReference = value,
                ReceiptNumber = "",
                OriginalReference = "",
                Errors = new FormErrors(),
            });
        }
    }

    public bool LooksUpByReference => _state.LooksUpByReference;

    public string OriginalReference
    {
        get => _state.OriginalReference;
        set
        {
            var next = Truncate(value);
            if (next == _state.OriginalReference) return;
            Set(_state with { OriginalReference = next, Errors = _state.Errors with { OriginalReference = null } });
        }
    }

    public string? OriginalReferenceError => _state.Errors.OriginalReference;

    public bool HasOriginalReferenceError => OriginalReferenceError != null;

    // Receipt number.

    public bool ShowReceiptNumber => _state.ShowReceiptNumber;

    public string ReceiptNumber
    {
        get => _state.ReceiptNumber;
        set
        {
            var next = new string(value.Where(c => c >= '0' && c <= '9').Take(TransactionFormState.ReceiptNumberMaxLength).ToArray());
            if (next == _state.ReceiptNumber) return;
            Set(_state with { ReceiptNumber = next, Errors = _state.Errors with { ReceiptNumber = null } });
        }
    }

    public string? ReceiptNumberError => _state.Errors.ReceiptNumber;

    public bool HasReceiptNumberError => ReceiptNumberError != null;

    // Original date.

    public bool ShowOriginalDate => _state.ShowOriginalDate;

    /// <summary>The original transaction cannot be in the future.</summary>
    public DateTime LatestDate => DateTime.Today;

    /// <summary>Nullable because the picker reports null when its text is cleared; a cleared date keeps the previous one.</summary>
    public DateTime? OriginalDate
    {
        get => _state.OriginalDate;
        set
        {
            if (value is not { } picked)
            {
                OnPropertyChanged();
                return;
            }
            if (picked.Date == _state.OriginalDate) return;
            Set(_state with { OriginalDate = picked.Date > DateTime.Today ? DateTime.Today : picked.Date });
        }
    }

    // Different terminal.

    public bool ShowOtherTerminalSwitch => _state.ShowOtherTerminalSwitch;

    public bool UseOtherTerminal
    {
        get => _state.UseOtherTerminal;
        set
        {
            if (value == _state.UseOtherTerminal) return;
            Set(_state with { UseOtherTerminal = value, OriginalTerminalId = "" });
        }
    }

    public bool ShowOriginalTerminal => _state.ShowOriginalTerminal;

    public string OriginalTerminalId
    {
        get => _state.OriginalTerminalId;
        set
        {
            var next = new string(value.Where(c => c >= '0' && c <= '9').ToArray());
            if (next == _state.OriginalTerminalId) return;
            Set(_state with { OriginalTerminalId = next, Errors = _state.Errors with { OriginalTerminalId = null } });
        }
    }

    public string? OriginalTerminalIdError => _state.Errors.OriginalTerminalId;

    public bool HasOriginalTerminalIdError => OriginalTerminalIdError != null;

    // Submit.

    public string StartButtonText => _state.Type == EcrTransactionType.Inquiry ? "Look up transaction" : "Start transaction";

    /// <summary>Validates; the state then carries the reasons, and the request is null when it cannot be sent.</summary>
    public TransactionRequest? Validate(string terminalSerial)
    {
        var (validated, request) = _state.Validated(terminalSerial);
        Set(validated);
        return request;
    }

    /// <summary>
    /// Shown once, then cleared so the next transaction starts fresh: the amount and
    /// the references are per transaction and must not linger into the next sale.
    /// </summary>
    public void ClearAfterResult()
    {
        CustomFields.Clear();
        Set(_state with
        {
            AmountDigits = "",
            MerchantReference = "",
            OriginalReference = "",
            CustomFieldRows = Array.Empty<CustomFieldRow>(),
        });
        AddCustomFieldCommand.NotifyCanExecuteChanged();
    }

    private static string Truncate(string value) =>
        value.Length <= TransactionFormState.MerchantReferenceMaxLength
            ? value
            : value[..TransactionFormState.MerchantReferenceMaxLength];
}

/// <summary>One editable row of the custom-field editor.</summary>
public sealed class CustomFieldRowViewModel : ObservableObject
{
    private readonly Action _changed;
    private string _label = "";
    private string _value = "";

    public CustomFieldRowViewModel(Action changed) => _changed = changed;

    public string Label
    {
        get => _label;
        set
        {
            if (SetProperty(ref _label, value ?? "")) _changed();
        }
    }

    public string Value
    {
        get => _value;
        set
        {
            if (SetProperty(ref _value, value ?? "")) _changed();
        }
    }
}
