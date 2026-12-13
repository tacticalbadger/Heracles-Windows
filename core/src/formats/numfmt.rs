//! Excel's number formats.
//!
//! A workbook holds a cell's number as a number, and beside it a format
//! that says how to show it: `0.075` with `0.0%` is "7.5%", and `46368`
//! with `yyyy-mm-dd` is a date. What a person saw in Excel is the number
//! as its format shows it, so that is what an import has to bring in.
//!
//! What is followed: the count of decimals, the thousands separator, a
//! percent sign, text and currency signs written into the format, a number
//! scaled by thousands, scientific notation, the separate parts a format may
//! have for negative numbers and for zero, and dates and times by the
//! format's own letters, with English names. What is not, fractions and
//! conditions, gives the number as General would show it.

/// One piece of a format.
#[derive(Debug, Clone, PartialEq)]
enum Token {
    /// Text to show as it is.
    Literal(String),
    /// A place for a digit: `0` shows a zero where there is none, `#`
    /// nothing, `?` a space.
    Digit(char),
    Point,
    Comma,
    Percent,
    Slash,
    /// `E+00`: the sign is always shown after `E+`, and only a minus
    /// after `E-`.
    Exponent { plus: bool, digits: usize },
    /// `@`, where a cell's text goes.
    Text,
    General,
    /// A run of one of the letters y, m, d, h, s, and how long it is.
    Date(char, usize),
    AmPm { short: bool, lower: bool },
    /// `[h]`, `[mm]`, `[s]`: time gone by, not the time of day.
    Elapsed(char, usize),
}

/// One of the parts of a format that `;` separates.
struct Section {
    tokens: Vec<Token>,
    /// True when the part is for numbers that meet a condition, `[>100]`.
    conditional: bool,
}

const MONTHS: [&str; 12] = [
    "January",
    "February",
    "March",
    "April",
    "May",
    "June",
    "July",
    "August",
    "September",
    "October",
    "November",
    "December",
];

const WEEKDAYS: [&str; 7] = ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"];

/// The last day Excel has: 31 December 9999.
const LAST_DAY: f64 = 2_958_465.0;

/// The format Excel has under a number of its own, for the ids a workbook
/// may use without writing the format out. The ones that follow the
/// system's region in Excel are given as the United States has them, which
/// is what the file format says they are.
pub fn builtin_format(id: u32) -> Option<&'static str> {
    Some(match id {
        0 => "General",
        1 => "0",
        2 => "0.00",
        3 => "#,##0",
        4 => "#,##0.00",
        5 => "\"$\"#,##0_);(\"$\"#,##0)",
        6 => "\"$\"#,##0_);[Red](\"$\"#,##0)",
        7 => "\"$\"#,##0.00_);(\"$\"#,##0.00)",
        8 => "\"$\"#,##0.00_);[Red](\"$\"#,##0.00)",
        9 => "0%",
        10 => "0.00%",
        11 => "0.00E+00",
        12 => "# ?/?",
        13 => "# ??/??",
        14 => "m/d/yyyy",
        15 => "d-mmm-yy",
        16 => "d-mmm",
        17 => "mmm-yy",
        18 => "h:mm AM/PM",
        19 => "h:mm:ss AM/PM",
        20 => "h:mm",
        21 => "h:mm:ss",
        22 => "m/d/yyyy h:mm",
        37 => "#,##0_);(#,##0)",
        38 => "#,##0_);[Red](#,##0)",
        39 => "#,##0.00_);(#,##0.00)",
        40 => "#,##0.00_);[Red](#,##0.00)",
        41 => "_(* #,##0_);_(* \\(#,##0\\);_(* \"-\"_);_(@_)",
        42 => "_(\"$\"* #,##0_);_(\"$\"* \\(#,##0\\);_(\"$\"* \"-\"_);_(@_)",
        43 => "_(* #,##0.00_);_(* \\(#,##0.00\\);_(* \"-\"??_);_(@_)",
        44 => "_(\"$\"* #,##0.00_);_(\"$\"* \\(#,##0.00\\);_(\"$\"* \"-\"??_);_(@_)",
        45 => "mm:ss",
        46 => "[h]:mm:ss",
        47 => "mmss.0",
        48 => "##0.0E+0",
        49 => "@",
        _ => return None,
    })
}

/// True when a format shows a number as a date or a time.
pub fn is_date_format(code: &str) -> bool {
    sections(code).first().is_some_and(Section::is_date)
}

/// A number as its format shows it. `date1904` is the workbook's setting
/// for where its dates count from.
pub fn format_value(value: f64, code: &str, date1904: bool) -> String {
    if !value.is_finite() {
        return String::new();
    }
    let sections = sections(code);
    if code.trim().is_empty() || sections.iter().any(|section| section.conditional) {
        return general(value);
    }
    // One part is for every number. Two are for zero and above, and below.
    // Three add a part for zero. A part for negatives is given the number
    // without its sign: the part itself says how a negative looks.
    let (section, unsigned) = match sections.len() {
        0 => return general(value),
        1 => (&sections[0], false),
        2 if value >= 0.0 => (&sections[0], false),
        2 => (&sections[1], true),
        _ if value > 0.0 => (&sections[0], false),
        _ if value < 0.0 => (&sections[1], true),
        _ => (&sections[2], false),
    };
    let shown = section.show(if unsigned { value.abs() } else { value }, date1904);
    shown.unwrap_or_else(|| general(value)).trim().to_string()
}

/// The parts of a format, split at each `;` that is not inside quotes or
/// brackets.
fn sections(code: &str) -> Vec<Section> {
    let mut parts = Vec::new();
    let mut part = String::new();
    let mut quoted = false;
    let mut bracketed = false;
    let mut chars = code.chars();
    while let Some(ch) = chars.next() {
        match ch {
            '"' if !bracketed => quoted = !quoted,
            '[' if !quoted => bracketed = true,
            ']' if !quoted => bracketed = false,
            '\\' if !quoted && !bracketed => {
                part.push(ch);
                part.extend(chars.next());
                continue;
            }
            ';' if !quoted && !bracketed => {
                parts.push(std::mem::take(&mut part));
                continue;
            }
            _ => {}
        }
        part.push(ch);
    }
    parts.push(part);
    parts.iter().map(|part| tokenise(part)).collect()
}

fn tokenise(part: &str) -> Section {
    let chars: Vec<char> = part.chars().collect();
    let mut tokens = Vec::new();
    let mut conditional = false;
    let follows = |at: usize, word: &str| {
        let word: Vec<char> = word.chars().collect();
        chars.len() >= at + word.len()
            && chars[at..at + word.len()].iter().zip(&word).all(|(have, want)| have.eq_ignore_ascii_case(want))
    };
    let mut at = 0;
    while at < chars.len() {
        let ch = chars[at];
        match ch {
            '"' => {
                let end = chars[at + 1..].iter().position(|ch| *ch == '"').map_or(chars.len(), |found| at + 1 + found);
                tokens.push(Token::Literal(chars[at + 1..end].iter().collect()));
                at = end + 1;
                continue;
            }
            '\\' => {
                if let Some(next) = chars.get(at + 1) {
                    tokens.push(Token::Literal(next.to_string()));
                }
                at += 2;
                continue;
            }
            // Room as wide as the character that follows: a space.
            '_' => {
                tokens.push(Token::Literal(" ".to_string()));
                at += 2;
                continue;
            }
            // Fill the cell's width with the character that follows. A
            // table cell has no width to fill.
            '*' => {
                at += 2;
                continue;
            }
            '[' => {
                let end = chars[at..].iter().position(|ch| *ch == ']').map_or(chars.len(), |found| at + found);
                let inside: String = chars[at + 1..end].iter().collect();
                let lower = inside.to_ascii_lowercase();
                let first = lower.chars().next();
                if let Some(symbol) = inside.strip_prefix('$') {
                    // A currency sign and, after a dash, a region.
                    let symbol = symbol.split('-').next().unwrap_or_default();
                    if !symbol.is_empty() {
                        tokens.push(Token::Literal(symbol.to_string()));
                    }
                } else if matches!(first, Some('h' | 'm' | 's')) && lower.chars().all(|ch| Some(ch) == first) {
                    tokens.push(Token::Elapsed(first.unwrap_or('h'), lower.chars().count()));
                } else if matches!(first, Some('<' | '>' | '=')) {
                    conditional = true;
                }
                // Anything else in brackets is a colour, which is not kept.
                at = end + 1;
                continue;
            }
            '0' | '#' | '?' => tokens.push(Token::Digit(ch)),
            '.' => tokens.push(Token::Point),
            ',' => tokens.push(Token::Comma),
            '%' => tokens.push(Token::Percent),
            '/' => tokens.push(Token::Slash),
            '@' => tokens.push(Token::Text),
            'E' | 'e' if matches!(chars.get(at + 1), Some('+' | '-')) => {
                let digits = chars[at + 2..].iter().take_while(|ch| matches!(ch, '0' | '#' | '?')).count();
                tokens.push(Token::Exponent { plus: chars[at + 1] == '+', digits });
                at += 2 + digits;
                continue;
            }
            'G' | 'g' if follows(at, "general") => {
                tokens.push(Token::General);
                at += 7;
                continue;
            }
            'A' | 'a' if follows(at, "am/pm") => {
                tokens.push(Token::AmPm { short: false, lower: false });
                at += 5;
                continue;
            }
            'A' | 'a' if follows(at, "a/p") => {
                tokens.push(Token::AmPm { short: true, lower: ch == 'a' });
                at += 3;
                continue;
            }
            _ if matches!(ch.to_ascii_lowercase(), 'y' | 'm' | 'd' | 'h' | 's') => {
                let letter = ch.to_ascii_lowercase();
                let run = chars[at..].iter().take_while(|ch| ch.to_ascii_lowercase() == letter).count();
                tokens.push(Token::Date(letter, run));
                at += run;
                continue;
            }
            _ => tokens.push(Token::Literal(ch.to_string())),
        }
        at += 1;
    }
    Section { tokens, conditional }
}

impl Section {
    fn is_date(&self) -> bool {
        self.tokens.iter().any(|token| matches!(token, Token::Date(..) | Token::AmPm { .. } | Token::Elapsed(..)))
    }

    /// The number as this part shows it, or `None` when the part asks for
    /// something that is not followed.
    fn show(&self, value: f64, date1904: bool) -> Option<String> {
        let has = |wanted: fn(&Token) -> bool| self.tokens.iter().any(wanted);
        if self.is_date() {
            return self.show_date(value, date1904);
        }
        if has(|token| matches!(token, Token::Digit(_))) {
            // A slash among the places for digits is a fraction.
            if has(|token| matches!(token, Token::Slash)) {
                return None;
            }
            return Some(self.show_number(value));
        }
        // No places for digits: the text of the part, around the plain
        // number where the part says General or has a place for text.
        let mut out = String::new();
        for token in &self.tokens {
            match token {
                Token::General | Token::Text => out.push_str(&general(value)),
                other => out.push_str(&plain(other)),
            }
        }
        Some(out)
    }

    fn show_number(&self, value: f64) -> String {
        let tokens = &self.tokens;
        let exponent_at = tokens.iter().position(|token| matches!(token, Token::Exponent { .. }));
        let number_end = exponent_at.unwrap_or(tokens.len());
        let point_at = tokens[..number_end].iter().position(|token| matches!(token, Token::Point));
        let whole_end = point_at.unwrap_or(number_end);
        let is_digit = |token: &Token| matches!(token, Token::Digit(_));
        let places = |range: std::ops::Range<usize>| -> Vec<char> {
            tokens[range].iter().filter_map(|token| if let Token::Digit(kind) = token { Some(*kind) } else { None }).collect()
        };
        let whole_places = places(0..whole_end);
        let part_places = places(point_at.map_or(number_end, |at| at + 1)..number_end);

        // A comma with a place for a digit after it separates thousands. A
        // comma right after the last such place divides by a thousand.
        let last_digit = tokens[..number_end].iter().rposition(is_digit);
        let mut grouped = false;
        let mut thousands = 0;
        let mut silent = vec![false; tokens.len()];
        for (index, token) in tokens[..number_end].iter().enumerate() {
            if !matches!(token, Token::Comma) {
                continue;
            }
            match last_digit {
                Some(last) if index < last && index < whole_end => {
                    grouped = true;
                    silent[index] = true;
                }
                Some(last) if index > last && tokens[last + 1..index].iter().all(|token| matches!(token, Token::Comma)) => {
                    thousands += 1;
                    silent[index] = true;
                }
                _ => {}
            }
        }

        let percents = tokens.iter().filter(|token| matches!(token, Token::Percent)).count();
        let mut magnitude = value.abs() * 100f64.powi(percents.min(400) as i32) / 1000f64.powi(thousands.min(400));
        // A format made to push the number past what a number can be.
        if !magnitude.is_finite() {
            return general(value);
        }
        let mut exponent = 0i32;
        if exponent_at.is_some() {
            // The exponent is a multiple of the count of whole places, so
            // that `##0.0E+0` counts in thousands.
            let step = whole_places.len().max(1) as i32;
            let scaled = |magnitude: f64, exponent: i32| magnitude / 10f64.powi(exponent);
            if magnitude > 0.0 {
                exponent = (magnitude.log10().floor() as i32).div_euclid(step) * step;
                // Rounding may carry the mantissa up to the next step.
                if rounded_digits(scaled(magnitude, exponent), part_places.len()).0.len() > step as usize {
                    exponent += step;
                }
            }
            magnitude = scaled(magnitude, exponent);
        }
        let (whole, part) = rounded_digits(magnitude, part_places.len());
        let whole: Vec<char> = whole.chars().collect();
        let part: Vec<char> = part.chars().collect();
        // Digits after the point are shown up to the last that is not a
        // zero, or that its place insists on.
        let shown_parts = (0..part.len()).rev().find(|&index| part[index] != '0' || part_places[index] == '0').map_or(0, |index| index + 1);

        let mut out = String::new();
        if value < 0.0 {
            out.push('-');
        }
        let mut whole_seen = 0;
        let mut part_seen = 0;
        let mut whole_written = false;
        let push_whole = |out: &mut String, digit: char, right: usize| {
            out.push(digit);
            if grouped && right > 0 && right % 3 == 0 {
                out.push(',');
            }
        };
        for (index, token) in tokens.iter().enumerate() {
            match token {
                Token::Digit(kind) if index < whole_end => {
                    let places = whole_places.len();
                    let empty = places.saturating_sub(whole.len());
                    let right = places - 1 - whole_seen;
                    if whole_seen < empty {
                        match kind {
                            '0' => push_whole(&mut out, '0', right),
                            '?' => out.push(' '),
                            _ => {}
                        }
                    } else if whole_seen == 0 {
                        // The first place takes every digit there is no
                        // other place for.
                        let extra = whole.len() - places;
                        for (offset, digit) in whole[..=extra].iter().enumerate() {
                            push_whole(&mut out, *digit, right + extra - offset);
                        }
                    } else {
                        push_whole(&mut out, whole[whole_seen + whole.len() - places], right);
                    }
                    whole_seen += 1;
                    whole_written = true;
                }
                Token::Point if Some(index) == point_at => {
                    // A format with no whole places still shows a whole part.
                    if !whole_written {
                        out.extend(whole.iter());
                    }
                    out.push('.');
                }
                Token::Digit(kind) if index < number_end => {
                    if part_seen < shown_parts {
                        out.push(part[part_seen]);
                    } else if *kind == '?' {
                        out.push(' ');
                    }
                    part_seen += 1;
                }
                Token::Exponent { plus, digits } => {
                    out.push('E');
                    if exponent < 0 {
                        out.push('-');
                    } else if *plus {
                        out.push('+');
                    }
                    out.push_str(&format!("{:0width$}", exponent.abs(), width = (*digits).max(1)));
                }
                Token::Comma if silent[index] => {}
                Token::Digit(_) | Token::General | Token::Text => {}
                other => out.push_str(&plain(other)),
            }
        }
        out
    }

    fn show_date(&self, value: f64, date1904: bool) -> Option<String> {
        if !(0.0..LAST_DAY + 1.0).contains(&value) {
            return None;
        }
        let tokens = &self.tokens;
        // Digits right after the seconds and a point are parts of a second.
        let part_digits = |index: usize| -> usize {
            if !matches!(tokens.get(index), Some(Token::Point)) || !matches!(tokens[..index].last(), Some(Token::Date('s', _))) {
                return 0;
            }
            tokens[index + 1..].iter().take_while(|token| matches!(token, Token::Digit(_))).count()
        };
        let finest = (0..tokens.len()).map(part_digits).max().unwrap_or(0).min(3);
        let unit = 10i64.pow(finest as u32);

        // Rounded once, to the finest thing shown, so that a moment before
        // midnight that rounds up is the next day and not 24:00.
        let moments = (value * 86_400.0 * unit as f64).round() as i64;
        let seconds = moments / unit;
        let parts = moments % unit;
        let days = seconds / 86_400;
        let hour = seconds % 86_400 / 3_600;
        let minute = seconds % 3_600 / 60;
        let second = seconds % 60;
        let (year, month, day, weekday) = calendar_day(days, date1904);
        let twelve = tokens.iter().any(|token| matches!(token, Token::AmPm { .. }));

        // `m` is minutes when it follows hours or comes before seconds.
        let is_time = |token: &Token, letter: char| {
            matches!(token, Token::Date(found, _) | Token::Elapsed(found, _) if *found == letter)
        };
        let is_part = |token: &&Token| matches!(token, Token::Date(..) | Token::Elapsed(..));
        let is_minute = |index: usize| {
            tokens[..index].iter().rev().find(is_part).is_some_and(|before| is_time(before, 'h'))
                || tokens[index + 1..].iter().find(is_part).is_some_and(|after| is_time(after, 's'))
        };
        let padded = |number: i64, width: usize| format!("{number:0width$}");

        let mut out = String::new();
        let mut index = 0;
        while index < tokens.len() {
            match &tokens[index] {
                Token::Date('y', run) if *run <= 2 => out.push_str(&padded(year % 100, 2)),
                Token::Date('y', _) => out.push_str(&padded(year, 4)),
                Token::Date('m', run) if *run >= 3 => {
                    let name = MONTHS[(month - 1) as usize];
                    out.push_str(match run {
                        3 => &name[..3],
                        5 => &name[..1],
                        _ => name,
                    });
                }
                Token::Date('m', run) if is_minute(index) => out.push_str(&padded(minute, *run)),
                Token::Date('m', run) => out.push_str(&padded(month, *run)),
                Token::Date('d', run) if *run >= 3 => {
                    let name = WEEKDAYS[weekday];
                    out.push_str(if *run == 3 { &name[..3] } else { name });
                }
                Token::Date('d', run) => out.push_str(&padded(day, *run)),
                Token::Date('h', run) => {
                    let shown = if twelve { (hour + 11) % 12 + 1 } else { hour };
                    out.push_str(&padded(shown, (*run).min(2)));
                }
                Token::Date(_, run) => out.push_str(&padded(second, (*run).min(2))),
                Token::AmPm { short, lower } => {
                    let name = match (hour < 12, short) {
                        (true, false) => "AM",
                        (false, false) => "PM",
                        (true, true) => "A",
                        (false, true) => "P",
                    };
                    out.push_str(&if *lower { name.to_ascii_lowercase() } else { name.to_string() });
                }
                Token::Elapsed('h', run) => out.push_str(&padded(seconds / 3_600, *run)),
                Token::Elapsed('m', run) => out.push_str(&padded(seconds / 60, *run)),
                Token::Elapsed(_, run) => out.push_str(&padded(seconds, *run)),
                Token::Point if part_digits(index) > 0 => {
                    let wanted = part_digits(index);
                    let digits = padded(parts, finest);
                    out.push('.');
                    out.push_str(&digits[..wanted.min(finest)]);
                    index += wanted;
                }
                Token::Digit(_) | Token::General | Token::Text | Token::Exponent { .. } => {}
                other => out.push_str(&plain(other)),
            }
            index += 1;
        }
        Some(out)
    }
}

/// What a piece of a format shows when it is only text.
fn plain(token: &Token) -> String {
    match token {
        Token::Literal(text) => text.clone(),
        Token::Point => ".".to_string(),
        Token::Comma => ",".to_string(),
        Token::Percent => "%".to_string(),
        Token::Slash => "/".to_string(),
        _ => String::new(),
    }
}

/// A number that is not negative, rounded to `places` after the point, as
/// its digits before the point (none for zero) and after it.
///
/// Excel shows a number from its first fifteen digits, and rounds a half
/// away from zero. So the number is first written out to fifteen digits,
/// and then rounded as that writing, digit by digit: 1.005 is held as a
/// hair under, is written 1.00500000000000, and shows as 1.01. Past
/// fifteen digits there are zeros, as in Excel.
fn rounded_digits(magnitude: f64, places: usize) -> (String, String) {
    let nothing = || (String::new(), "0".repeat(places));
    if magnitude == 0.0 || !magnitude.is_finite() {
        return nothing();
    }
    let written = format!("{magnitude:.14e}");
    let Some((mantissa, exponent)) = written.split_once('e') else { return nothing() };
    let mut digits: Vec<u8> = mantissa.bytes().filter(u8::is_ascii_digit).map(|digit| digit - b'0').collect();
    // How many of the digits stand before the point. None or fewer for a
    // number under one.
    let mut point = exponent.parse::<i64>().unwrap_or(0) + 1;

    // The digits to keep: those before the point, and `places` after it.
    let keep = point + places as i64;
    if keep < 0 {
        return nothing();
    }
    let keep = keep as usize;
    if keep < digits.len() {
        let rounds_up = digits[keep] >= 5;
        digits.truncate(keep);
        if rounds_up {
            let mut at = keep;
            loop {
                if at == 0 {
                    // Every digit was a nine: one more digit, before the point.
                    digits.insert(0, 1);
                    point += 1;
                    break;
                }
                at -= 1;
                if digits[at] == 9 {
                    digits[at] = 0;
                } else {
                    digits[at] += 1;
                    break;
                }
            }
        }
    } else {
        digits.resize(keep, 0);
    }
    let text = |digits: &[u8]| digits.iter().map(|digit| char::from(b'0' + digit)).collect::<String>();
    if point <= 0 {
        // Under one: nothing before the point, and zeros before the digits.
        let zeros = (point.unsigned_abs() as usize).min(places);
        return (String::new(), format!("{}{}", "0".repeat(zeros), text(&digits)));
    }
    let point = (point as usize).min(digits.len());
    (text(&digits[..point]), text(&digits[point..]))
}

/// A number as Excel's General format shows it: whole when it is whole, ten
/// digits at most, and with an exponent once it is too long or too small
/// to read.
fn general(value: f64) -> String {
    if !value.is_finite() {
        return String::new();
    }
    if value == 0.0 {
        return "0".to_string();
    }
    let trimmed = |text: String| {
        if text.contains('.') { text.trim_end_matches('0').trim_end_matches('.').to_string() } else { text }
    };
    let magnitude = value.abs();
    let exponent = magnitude.log10().floor() as i32;
    let shown = if !(1e-9..1e11).contains(&magnitude) {
        let mut exponent = exponent;
        let mut mantissa = trimmed(format!("{:.5}", magnitude / 10f64.powi(exponent)));
        if mantissa == "10" {
            mantissa = "1".to_string();
            exponent += 1;
        }
        format!("{mantissa}E{}{:02}", if exponent < 0 { '-' } else { '+' }, exponent.abs())
    } else {
        let before = if exponent >= 0 { exponent as usize + 1 } else { 1 };
        trimmed(format!("{:.*}", 10usize.saturating_sub(before), magnitude))
    };
    if value < 0.0 { format!("-{shown}") } else { shown }
}

/// The year, month, day, and day of the week (Sunday is 0) of a day
/// counted the way a workbook counts them.
///
/// In the usual system day 1 is 1 January 1900, and day 60 is a 29
/// February 1900 that never was: Lotus 1-2-3 counted one, Excel kept it,
/// and every file since holds days counted that way. It is shown as Excel
/// shows it.
fn calendar_day(days: i64, date1904: bool) -> (i64, i64, i64, usize) {
    const DAYS_TO_1970_FROM_1904: i64 = 24_107;
    const DAYS_TO_1970_FROM_1900: i64 = 25_569;
    if date1904 {
        let since_1970 = days - DAYS_TO_1970_FROM_1904;
        let (year, month, day) = civil_from_days(since_1970);
        return (year, month, day, (since_1970 + 4).rem_euclid(7) as usize);
    }
    // Excel's days of the week run on through the day that never was.
    let weekday = (days + 6).rem_euclid(7) as usize;
    if days == 60 {
        return (1900, 2, 29, weekday);
    }
    let since_1970 = days - DAYS_TO_1970_FROM_1900 + i64::from(days < 60);
    let (year, month, day) = civil_from_days(since_1970);
    (year, month, day, weekday)
}

/// The calendar date of a count of days since 1 January 1970.
fn civil_from_days(days: i64) -> (i64, i64, i64) {
    let shifted = days + 719_468;
    let era = shifted.div_euclid(146_097);
    let day_of_era = shifted.rem_euclid(146_097);
    let year_of_era = (day_of_era - day_of_era / 1_460 + day_of_era / 36_524 - day_of_era / 146_096) / 365;
    let day_of_year = day_of_era - (365 * year_of_era + year_of_era / 4 - year_of_era / 100);
    let shifted_month = (5 * day_of_year + 2) / 153;
    let day = day_of_year - (153 * shifted_month + 2) / 5 + 1;
    let month = if shifted_month < 10 { shifted_month + 3 } else { shifted_month - 9 };
    (year_of_era + era * 400 + i64::from(month <= 2), month, day)
}
