using AmwalECR.Example.Core.Transaction;
using AmwalPay.Ecr;
using Xunit;

namespace AmwalECR.Example.Tests;

public class TransactionFormStateTests
{
    private const string Serial = "TW123";
    private static readonly DateTime Day = new(2026, 8, 9);

    private static TransactionFormState Form(EcrTransactionType type) =>
        new() { Type = type, OriginalDate = Day };

    [Theory]
    [InlineData(EcrTransactionType.Sale, true, false, false)]
    [InlineData(EcrTransactionType.Void, false, true, false)]
    [InlineData(EcrTransactionType.Refund, true, true, true)]
    [InlineData(EcrTransactionType.Inquiry, false, true, true)]
    public void The_fields_shown_follow_the_type_flags(EcrTransactionType type, bool amount, bool receipt, bool date)
    {
        var form = Form(type);

        Assert.Equal(amount, type.RequiresAmount());
        Assert.Equal(receipt, form.ShowReceiptNumber);
        Assert.Equal(date, form.ShowOriginalDate);
        Assert.Equal(type != EcrTransactionType.Sale, form.ShowOtherTerminalSwitch);
        Assert.Equal(type == EcrTransactionType.Sale, form.ShowMerchantReference);
        Assert.Equal(type == EcrTransactionType.Inquiry, form.ShowReferenceSwitch);
    }

    [Fact]
    public void Looking_up_by_reference_swaps_the_receipt_and_date_fields_for_the_reference()
    {
        var form = Form(EcrTransactionType.Inquiry) with { LookUpByReference = true };

        Assert.True(form.LooksUpByReference);
        Assert.False(form.ShowReceiptNumber);
        Assert.False(form.ShowOriginalDate);
    }

    [Fact]
    public void Only_an_inquiry_can_look_up_by_reference()
    {
        var form = Form(EcrTransactionType.Refund) with { LookUpByReference = true };

        Assert.False(form.LooksUpByReference);
        Assert.True(form.ShowReceiptNumber);
    }

    [Fact]
    public void The_original_terminal_needs_the_switch_and_a_type_that_allows_it()
    {
        Assert.False((Form(EcrTransactionType.Void) with { UseOtherTerminal = false }).ShowOriginalTerminal);
        Assert.True((Form(EcrTransactionType.Void) with { UseOtherTerminal = true }).ShowOriginalTerminal);
        Assert.False((Form(EcrTransactionType.Sale) with { UseOtherTerminal = true }).ShowOriginalTerminal);
    }

    [Fact]
    public void The_date_defaults_to_today_and_goes_on_the_wire_as_yyyyMMdd()
    {
        Assert.Equal(DateTime.Today, new TransactionFormState().OriginalDate);
        Assert.Equal("20260809", Form(EcrTransactionType.Refund).OriginalDateOnWire);
        Assert.Equal("09 Aug 2026", Form(EcrTransactionType.Refund).OriginalDateLabel);
    }

    [Fact]
    public void An_empty_sale_amount_is_required()
    {
        var (form, request) = Form(EcrTransactionType.Sale).Validated(Serial);

        Assert.Null(request);
        Assert.Equal("Required field", form.Errors.Amount);
    }

    [Theory]
    [InlineData("9", "minimum amount allowed is 0.010")]
    [InlineData("100000001", "maximum amount allowed is 100000.000")]
    public void The_amount_must_be_within_the_limits(string digits, string error)
    {
        var (form, request) = (Form(EcrTransactionType.Sale) with { AmountDigits = digits }).Validated(Serial);

        Assert.Null(request);
        Assert.Equal(error, form.Errors.Amount);
    }

    [Theory]
    [InlineData("10", 0.010)]
    [InlineData("1234", 1.234)]
    [InlineData("100000000", 100000.000)]
    public void An_amount_within_the_limits_is_sent(string digits, double expected)
    {
        var (form, request) = (Form(EcrTransactionType.Sale) with { AmountDigits = digits }).Validated(Serial);

        Assert.False(form.Errors.Any);
        Assert.NotNull(request);
        Assert.Equal(EcrTransactionType.Sale, request!.Type);
        Assert.Equal(Serial, request.TerminalSerial);
        Assert.Equal((decimal)expected, request.Amount);
    }

    [Fact]
    public void A_void_needs_a_receipt_number_but_no_amount()
    {
        var (form, request) = Form(EcrTransactionType.Void).Validated(Serial);
        Assert.Null(request);
        Assert.Null(form.Errors.Amount);
        Assert.Equal("Enter the receipt number of the transaction to act on", form.Errors.ReceiptNumber);

        (form, request) = (Form(EcrTransactionType.Void) with { ReceiptNumber = "24", AmountDigits = "5000" }).Validated(Serial);
        Assert.NotNull(request);
        Assert.Null(request!.Amount);
        Assert.Equal("24", request.ReceiptNumber);
        Assert.Equal("", request.TransactionDate);
    }

    [Fact]
    public void A_refund_carries_amount_receipt_number_and_date()
    {
        var (_, request) = (Form(EcrTransactionType.Refund) with { AmountDigits = "500", ReceiptNumber = "7" }).Validated(Serial);

        Assert.NotNull(request);
        Assert.Equal(0.5m, request!.Amount);
        Assert.Equal("7", request.ReceiptNumber);
        Assert.Equal("20260809", request.TransactionDate);
    }

    [Fact]
    public void A_refund_missing_everything_reports_every_missing_field()
    {
        var (form, request) = Form(EcrTransactionType.Refund).Validated(Serial);

        Assert.Null(request);
        Assert.NotNull(form.Errors.Amount);
        Assert.NotNull(form.Errors.ReceiptNumber);
    }

    [Fact]
    public void A_different_terminal_must_be_named_when_the_switch_is_on()
    {
        var form = Form(EcrTransactionType.Void) with { ReceiptNumber = "24", UseOtherTerminal = true };

        var (invalid, request) = form.Validated(Serial);
        Assert.Null(request);
        Assert.Equal("Enter the terminal the original was taken on", invalid.Errors.OriginalTerminalId);

        (_, request) = (form with { OriginalTerminalId = "31629" }).Validated(Serial);
        Assert.Equal("31629", request!.OriginalTerminalId);
    }

    [Fact]
    public void An_original_terminal_left_over_from_a_hidden_switch_is_not_sent()
    {
        var form = Form(EcrTransactionType.Void) with { ReceiptNumber = "24", OriginalTerminalId = "31629", UseOtherTerminal = false };

        Assert.Equal("", form.Validated(Serial).Request!.OriginalTerminalId);
    }

    [Fact]
    public void An_inquiry_by_receipt_number_needs_the_number_and_sends_the_date()
    {
        var (form, request) = Form(EcrTransactionType.Inquiry).Validated(Serial);
        Assert.Null(request);
        Assert.NotNull(form.Errors.ReceiptNumber);

        (_, request) = (Form(EcrTransactionType.Inquiry) with { ReceiptNumber = "24" }).Validated(Serial);
        Assert.Equal("24", request!.ReceiptNumber);
        Assert.Equal("20260809", request.TransactionDate);
        Assert.False(request.LooksUpByReference);
    }

    [Fact]
    public void An_inquiry_by_reference_needs_the_reference_and_sends_no_receipt_number_or_date()
    {
        var form = Form(EcrTransactionType.Inquiry) with { LookUpByReference = true, ReceiptNumber = "24" };

        var (invalid, request) = form.Validated(Serial);
        Assert.Null(request);
        Assert.Equal("Enter the reference the transaction was sent with", invalid.Errors.OriginalReference);
        Assert.Null(invalid.Errors.ReceiptNumber);

        (_, request) = (form with { OriginalReference = "  ORDER-77 " }).Validated(Serial);
        Assert.True(request!.LooksUpByReference);
        Assert.Equal("ORDER-77", request.OriginalReference);
        Assert.Equal("", request.MerchantReference);
        Assert.Equal("", request.ReceiptNumber);
        Assert.Equal("", request.TransactionDate);
    }

    [Fact]
    public void A_sale_reference_is_optional_and_trimmed()
    {
        var sale = Form(EcrTransactionType.Sale) with { AmountDigits = "1000" };

        Assert.Equal("", sale.Validated(Serial).Request!.MerchantReference);
        Assert.Equal("ORDER-1", (sale with { MerchantReference = " ORDER-1 " }).Validated(Serial).Request!.MerchantReference);
    }

    [Theory]
    [InlineData("ABC-123_x.y", null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("has space", "Use printable ASCII without spaces, '&' or '='")]
    [InlineData("a&b", "Use printable ASCII without spaces, '&' or '='")]
    [InlineData("a=b", "Use printable ASCII without spaces, '&' or '='")]
    [InlineData("café", "Use printable ASCII without spaces, '&' or '='")]
    [InlineData("tab\there", "Use printable ASCII without spaces, '&' or '='")]
    [InlineData("123456789012345678901234567890123", "A merchant reference is at most 32 characters")]
    [InlineData("12345678901234567890123456789012", null)]
    public void The_merchant_reference_follows_the_sdks_rules(string reference, string? error) =>
        Assert.Equal(error, TransactionFormState.MerchantReferenceError(reference));

    [Fact]
    public void An_invalid_sale_reference_blocks_the_sale()
    {
        var (form, request) = (Form(EcrTransactionType.Sale) with { AmountDigits = "1000", MerchantReference = "a b" }).Validated(Serial);

        Assert.Null(request);
        Assert.NotNull(form.Errors.MerchantReference);
    }

    [Fact]
    public void Validation_returns_the_form_with_errors_and_clears_them_once_fixed()
    {
        var sale = Form(EcrTransactionType.Sale);
        var (withError, _) = sale.Validated(Serial);
        Assert.True(withError.Errors.Any);

        var (fixedForm, request) = (withError with { AmountDigits = "1000" }).Validated(Serial);
        Assert.False(fixedForm.Errors.Any);
        Assert.NotNull(request);
    }

    private static TransactionFormState SaleWith(params (string Label, string Value)[] rows) =>
        Form(EcrTransactionType.Sale) with
        {
            AmountDigits = "1000",
            CustomFieldRows = rows.Select(r => new CustomFieldRow(r.Label, r.Value)).ToList(),
        };

    [Fact]
    public void Custom_fields_are_offered_for_a_sale_only()
    {
        Assert.True(Form(EcrTransactionType.Sale).ShowCustomFields);
        Assert.False(Form(EcrTransactionType.Void).ShowCustomFields);
        Assert.False(Form(EcrTransactionType.Refund).ShowCustomFields);
        Assert.False(Form(EcrTransactionType.Inquiry).ShowCustomFields);
    }

    [Fact]
    public void Custom_fields_are_sent_in_order_with_labels_trimmed_and_values_as_typed()
    {
        var request = SaleWith((" Table ", "12"), ("Note", " no onions ")).Validated(Serial).Request!;

        Assert.Equal(
            new[] { new EcrCustomField("Table", "12"), new EcrCustomField("Note", " no onions ") },
            request.CustomFields);
    }

    [Fact]
    public void Blank_rows_are_skipped_and_an_empty_value_is_allowed()
    {
        var request = SaleWith(("", ""), ("Points", ""), ("  ", "")).Validated(Serial).Request!;

        Assert.Equal(new[] { new EcrCustomField("Points", "") }, request.CustomFields);
        Assert.Empty(SaleWith().Validated(Serial).Request!.CustomFields);
    }

    [Fact]
    public void Another_type_sends_no_custom_fields_even_if_rows_were_typed()
    {
        var form = Form(EcrTransactionType.Void) with
        {
            ReceiptNumber = "000012",
            CustomFieldRows = new[] { new CustomFieldRow("Table", "12") },
        };

        Assert.Empty(form.Validated(Serial).Request!.CustomFields);
    }

    [Theory]
    [InlineData("", "x", "Custom field 1: enter a label")]
    [InlineData("A=B", "x", "Custom field 1: no '&', '=', line breaks or tabs")]
    [InlineData("Note", "a&b", "Custom field 1: no '&', '=', line breaks or tabs")]
    [InlineData("Note", "line\nbreak", "Custom field 1: no '&', '=', line breaks or tabs")]
    public void A_field_that_breaks_a_rule_is_not_sent(string label, string value, string error)
    {
        var (form, request) = SaleWith((label, value)).Validated(Serial);

        Assert.Null(request);
        Assert.Equal(error, form.Errors.CustomFields);
    }

    [Fact]
    public void Lengths_count_and_duplicate_labels_are_refused()
    {
        Assert.Null(SaleWith((new string('L', 50), new string('V', 250))).Validated(Serial).Form.Errors.CustomFields);
        Assert.Equal(
            "Custom field 1: a label is at most 50 characters",
            SaleWith((new string('L', 51), "")).Validated(Serial).Form.Errors.CustomFields);
        Assert.Equal(
            "Custom field 1: a value is at most 250 characters",
            SaleWith(("L", new string('V', 251))).Validated(Serial).Form.Errors.CustomFields);
        // Labels may repeat.
        Assert.Null(SaleWith(("Table", "1"), (" Table", "2")).Validated(Serial).Form.Errors.CustomFields);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(EcrPrintAt.CardScreen)]
    [InlineData(EcrPrintAt.Receipt)]
    [InlineData(EcrPrintAt.Both)]
    public void The_one_print_at_choice_goes_with_the_fields(EcrPrintAt? printAt)
    {
        var request = (SaleWith(("Table", "12"), ("Waiter", "Ali")) with { PrintAt = printAt }).Validated(Serial).Request!;

        Assert.Equal(new[] { new EcrCustomField("Table", "12"), new EcrCustomField("Waiter", "Ali") }, request.CustomFields);
        Assert.Equal(printAt, request.PrintAt);
    }

    [Fact]
    public void Without_fields_no_print_at_is_sent()
    {
        var request = (SaleWith(("", "")) with { PrintAt = EcrPrintAt.Both }).Validated(Serial).Request!;

        Assert.Empty(request.CustomFields);
        Assert.Null(request.PrintAt);
    }

    [Fact]
    public void An_undefined_print_at_is_named_and_nothing_is_sent()
    {
        var (form, request) = (SaleWith(("Table", "12")) with { PrintAt = (EcrPrintAt)7 }).Validated(Serial);

        Assert.Null(request);
        Assert.Equal("Show the custom fields on the card screen, the receipt or both", form.Errors.CustomFields);
    }

    [Fact]
    public void The_print_at_choices_start_with_the_default()
    {
        Assert.Equal(
            new[] { "Default (card screen)", "Card screen", "Receipt", "Both" },
            PrintAtOption.All.Select(o => o.Label).ToArray());
        Assert.Equal(
            new EcrPrintAt?[] { null, EcrPrintAt.CardScreen, EcrPrintAt.Receipt, EcrPrintAt.Both },
            PrintAtOption.All.Select(o => o.Value).ToArray());
    }

    [Fact]
    public void Eleven_fields_are_refused_and_ten_can_be_added()
    {
        var ten = Enumerable.Range(1, 10).Select(i => ($"L{i}", "v")).ToArray();
        var eleven = Enumerable.Range(1, 11).Select(i => ($"L{i}", "v")).ToArray();

        Assert.False(SaleWith(ten).CanAddCustomField);
        Assert.True(SaleWith(ten[..9]).CanAddCustomField);
        Assert.Equal("At most 10 custom fields", SaleWith(eleven).Validated(Serial).Form.Errors.CustomFields);
    }

    // Result screen time.

    [Theory]
    [InlineData(EcrTransactionType.Sale, true)]
    [InlineData(EcrTransactionType.Void, true)]
    [InlineData(EcrTransactionType.Refund, true)]
    [InlineData(EcrTransactionType.Inquiry, false)]
    public void The_result_screen_time_is_offered_where_the_terminal_shows_a_result(EcrTransactionType type, bool shown)
    {
        Assert.Equal(shown, Form(type).ShowReceiptTimeout);
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData("30", 30)]
    [InlineData("60", 60)]
    [InlineData(" 45 ", 45)]
    public void A_whole_number_from_1_to_60_is_sent(string typed, int expected)
    {
        var result = (Form(EcrTransactionType.Sale) with { AmountDigits = "1234", ReceiptTimeoutText = typed }).Validated(Serial);

        Assert.Null(result.Form.Errors.ReceiptTimeout);
        Assert.Equal(expected, result.Request!.ReceiptTimeout);
    }

    [Fact]
    public void Blank_leaves_the_terminal_default()
    {
        var result = (Form(EcrTransactionType.Sale) with { AmountDigits = "1234" }).Validated(Serial);

        Assert.Null(result.Request!.ReceiptTimeout);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("61")]
    [InlineData("-5")]
    [InlineData("1.5")]
    [InlineData("30.0")]
    [InlineData("abc")]
    [InlineData("99999999999")]
    public void Anything_else_is_refused_before_sending(string typed)
    {
        var result = (Form(EcrTransactionType.Sale) with { AmountDigits = "1234", ReceiptTimeoutText = typed }).Validated(Serial);

        Assert.Null(result.Request);
        Assert.Equal("Enter whole seconds from 1 to 60", result.Form.Errors.ReceiptTimeout);
    }

    [Fact]
    public void An_inquiry_ignores_a_leftover_result_screen_time()
    {
        var result = (Form(EcrTransactionType.Inquiry) with { ReceiptNumber = "24", ReceiptTimeoutText = "abc" }).Validated(Serial);

        Assert.NotNull(result.Request);
        Assert.Null(result.Request!.ReceiptTimeout);
    }
}
