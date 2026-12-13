//! Excel's number formats: a cell's number shown the way its format says,
//! which is the way Excel showed it.

use heracles_core::formats::numfmt::{builtin_format, format_value, is_date_format};

fn check(rows: &[(f64, &str, &str)]) {
    for (value, code, expected) in rows {
        assert_eq!(format_value(*value, code, false), *expected, "{value} as {code}");
    }
}

#[test]
fn digits_decimals_and_thousands() {
    check(&[
        (1234.5, "#,##0.00", "1,234.50"),
        (1234567.891, "#,##0", "1,234,568"),
        (5.0, "#,##0", "5"),
        (0.0, "#,##0.00", "0.00"),
        (7.0, "000", "007"),
        (0.5, "#.##", ".5"),
        (5.0, "#.##", "5."),
        (3.14159, "0.0#", "3.14"),
        (3.1, "0.0#", "3.1"),
        (12.0, "0.00", "12.00"),
        (123456.0, "0", "123456"),
        (5.0, "0,000", "0,005"),
    ]);
}

#[test]
fn percent_currency_and_text_written_into_a_format() {
    check(&[
        (0.075, "0.0%", "7.5%"),
        (0.5, "0%", "50%"),
        (1234.5, "\"$\"#,##0.00", "$1,234.50"),
        (1234.5, "$#,##0.00", "$1,234.50"),
        (1234.5, "[$€-407]#,##0.00", "€1,234.50"),
        (1234.5, "#,##0.00 [$kr-41D]", "1,234.50 kr"),
        (12.0, "0 \"units\"", "12 units"),
        (12.0, "0\\ \\k\\g", "12 kg"),
        (1.5, "[Red]0.00", "1.50"),
        (5.0, "_(* #,##0.00_)", "5.00"),
        (5551234.0, "000-0000", "555-1234"),
    ]);
}

#[test]
fn a_format_has_a_part_for_negatives_and_one_for_zero() {
    check(&[
        (-5.0, "0.00", "-5.00"),
        (-1234.5, "#,##0.00;(#,##0.00)", "(1,234.50)"),
        (1234.5, "#,##0.00;(#,##0.00)", "1,234.50"),
        (-3.0, "0;[Red]-0", "-3"),
        (0.0, "0;-0;\"zero\"", "zero"),
        (4.0, "0;-0;\"zero\"", "4"),
        (-4.0, "0;-0;\"zero\"", "-4"),
        (0.0, "0;(0)", "0"),
        (7.0, ";;;", ""),
    ]);
}

#[test]
fn scaling_and_scientific() {
    check(&[
        (1234567.0, "0.0,,", "1.2"),
        (1234567.0, "#,##0,", "1,235"),
        (12345.0, "0.00E+00", "1.23E+04"),
        (0.00012345, "0.00E+00", "1.23E-04"),
        (12345.0, "0.0E-0", "1.2E4"),
        (123456.0, "##0.0E+0", "123.5E+3"),
        (0.0, "0.00E+00", "0.00E+00"),
    ]);
}

/// Review Focus 1. Excel rounds a half away from zero, on the number as it
/// is written and not as it is held: 1.005 is 1.01 there.
#[test]
fn a_number_on_a_rounding_edge_rounds_as_excel_rounds_it() {
    check(&[
        (0.5, "0", "1"),
        (1.5, "0", "2"),
        (2.5, "0", "3"),
        (-2.5, "0", "-3"),
        (1.005, "0.00", "1.01"),
        (0.285, "0.00", "0.29"),
        (2.675, "0.00", "2.68"),
        (0.125, "0.00", "0.13"),
        (0.045, "0.0%", "4.5%"),
        (0.0045, "0%", "0%"),
        (0.4, "0", "0"),
        (0.49, "0", "0"),
        (999.995, "#,##0.00", "1,000.00"),
    ]);
}

/// Found by the final review: the first way of rounding nudged a number up
/// by a few parts in its last place, which is half a unit or more once the
/// number is past fifteen digits.
#[test]
fn a_large_number_keeps_its_last_digit() {
    check(&[
        (861234567890123.0, "0", "861234567890123"),
        (6000000000000.0, "#,##0.00", "6,000,000,000,000.00"),
        (1e15, "0", "1000000000000000"),
        (999999999999999.0, "0", "999999999999999"),
        (123456789.125, "0.00", "123456789.13"),
        (4503599627370497.0, "0", "4503599627370500"),
        // Past fifteen digits Excel shows zeros, and so does this.
        (12345678901234567890.0, "0", "12345678901234600000"),
        (0.1 + 0.2, "0.0000000000000000", "0.3000000000000000"),
        (1e300, "0.0E+0", "1.0E+300"),
    ]);
}

#[test]
fn a_format_made_to_overflow_shows_something_and_does_not_crash() {
    for code in ["0%%%%%E+00", "0%%%%%%%%%%%%%%%%%%%%%%%%%%%%%%%%%%%%%%%%", "0,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,", "0.0E+0"] {
        for value in [1e300, 1e-300, f64::MAX, f64::MIN_POSITIVE, -1e300] {
            let _ = format_value(value, code, false);
        }
    }
    assert_eq!(format_value(1e300, "0", false).len(), 301);
}

#[test]
fn general_is_the_plain_number() {
    check(&[
        (3.0, "General", "3"),
        (-17.0, "General", "-17"),
        (0.0, "General", "0"),
        (0.1 + 0.2, "General", "0.3"),
        (-0.5, "General", "-0.5"),
        (1234.5678, "general", "1234.5678"),
        (1234567.891234, "General", "1234567.891"),
        (12345678901.0, "General", "12345678901"),
        (123456789012.0, "General", "1.23457E+11"),
        (1e21, "General", "1E+21"),
        (0.0000000001, "General", "1E-10"),
        (5.0, "\"about \"General", "about 5"),
        (5.0, "", "5"),
        (5.0, "@", "5"),
    ]);
}

#[test]
fn what_cannot_be_followed_gives_the_plain_number() {
    check(&[(0.5, "# ?/?", "0.5"), (5.0, "[>100]0;0.0", "5"), (0.25, "# ??/??", "0.25")]);
}

#[test]
fn dates() {
    // 46368 is 12 December 2026, a Saturday.
    check(&[
        (46368.0, "yyyy-mm-dd", "2026-12-12"),
        (46368.0, "m/d/yyyy", "12/12/2026"),
        (46023.0, "m/d/yy", "1/1/26"),
        (46023.0, "dd/mm/yyyy", "01/01/2026"),
        (46368.0, "d mmm yy", "12 Dec 26"),
        (46368.0, "dddd, mmmm d, yyyy", "Saturday, December 12, 2026"),
        (46368.0, "ddd d", "Sat 12"),
        (46368.0, "mmmmm", "D"),
        (46368.0, "d-mmm-yy", "12-Dec-26"),
        (46368.0, "[$-409]mmmm d, yyyy;@", "December 12, 2026"),
        (46368.0, "yyyy\"年\"m\"月\"d\"日\"", "2026年12月12日"),
        (36526.0, "yyyy-mm-dd", "2000-01-01"),
        (45351.0, "yyyy-mm-dd", "2024-02-29"),
    ]);
}

#[test]
fn times() {
    check(&[
        (0.5, "h:mm", "12:00"),
        (0.75, "h:mm AM/PM", "6:00 PM"),
        (0.0, "h:mm AM/PM", "12:00 AM"),
        (0.25, "hh:mm:ss", "06:00:00"),
        (0.25, "h:mm a/p", "6:00 a"),
        (46368.75, "d mmm yy h:mm AM/PM", "12 Dec 26 6:00 PM"),
        (46368.5, "mm/dd/yy hh:mm", "12/12/26 12:00"),
        (0.000011574, "mm:ss", "00:01"),
        (1.5, "[h]:mm:ss", "36:00:00"),
        (0.5, "[m]", "720"),
        (0.000011574, "[ss]", "01"),
        (0.50000579, "h:mm:ss.0", "12:00:00.5"),
        // A moment that rounds up to midnight is the next day.
        (46367.999999, "yyyy-mm-dd h:mm:ss", "2026-12-12 0:00:00"),
    ]);
}

#[test]
fn the_year_1900_as_excel_has_it() {
    // Excel counts a 29 February 1900 that never was, and files hold its count.
    check(&[
        (1.0, "yyyy-mm-dd", "1900-01-01"),
        (59.0, "yyyy-mm-dd", "1900-02-28"),
        (60.0, "yyyy-mm-dd", "1900-02-29"),
        (61.0, "yyyy-mm-dd", "1900-03-01"),
    ]);
}

#[test]
fn the_1904_date_system() {
    assert_eq!(format_value(0.0, "yyyy-mm-dd", true), "1904-01-01");
    assert_eq!(format_value(44906.0, "yyyy-mm-dd", true), "2026-12-12");
}

#[test]
fn a_date_before_the_calendar_begins_is_the_plain_number() {
    assert_eq!(format_value(-5.0, "yyyy-mm-dd", false), "-5");
}

#[test]
fn the_formats_excel_has_built_in() {
    assert_eq!(builtin_format(0), Some("General"));
    assert_eq!(builtin_format(9), Some("0%"));
    assert_eq!(builtin_format(14), Some("m/d/yyyy"));
    assert_eq!(builtin_format(22), Some("m/d/yyyy h:mm"));
    assert_eq!(builtin_format(49), Some("@"));
    assert_eq!(builtin_format(23), None);
    assert_eq!(builtin_format(200), None);

    let shown = |id: u32, value: f64| format_value(value, builtin_format(id).unwrap(), false);
    assert_eq!(shown(4, 1234.5), "1,234.50");
    assert_eq!(shown(7, -1234.5), "($1,234.50)");
    assert_eq!(shown(10, 0.075), "7.50%");
    assert_eq!(shown(15, 46368.0), "12-Dec-26");
    assert_eq!(shown(20, 0.5), "12:00");
    assert_eq!(shown(37, -12.0), "(12)");
    assert_eq!(shown(43, 0.0), "-");
    // The fill that pushes the sign to the cell's edge has no cell to fill.
    assert_eq!(shown(44, 1234.5), "$1,234.50");
    assert_eq!(shown(46, 1.5), "36:00:00");
    assert_eq!(shown(47, 0.50000579), "0000.5");
}

#[test]
fn which_formats_are_dates() {
    for code in ["yyyy-mm-dd", "[h]:mm", "h:mm AM/PM", "d-mmm", "[$-409]mmmm d, yyyy"] {
        assert!(is_date_format(code), "{code}");
    }
    for code in ["0.00", "\"day\" 0", "General", "@", "#,##0", "[Red]0", "0.00E+00", ""] {
        assert!(!is_date_format(code), "{code}");
    }
}

#[test]
fn a_number_that_is_not_one_shows_nothing() {
    assert_eq!(format_value(f64::NAN, "0.00", false), "");
    assert_eq!(format_value(f64::INFINITY, "General", false), "");
}
