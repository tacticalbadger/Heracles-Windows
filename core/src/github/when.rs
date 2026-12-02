//! Times as GitHub writes them: UTC, to the second, `2026-11-27T12:34:56Z`.
//! Written this way they sort in time order, so two are compared as text.

use time::{Date, Month, OffsetDateTime, PrimitiveDateTime, Time};

/// Seconds since 1970 for a time as GitHub writes it, or as the library
/// does, with a fraction of a second. `None` for anything else.
pub(crate) fn epoch(text: &str) -> Option<i64> {
    let bytes = text.as_bytes();
    // "YYYY-MM-DDTHH:MM:SS", then an optional fraction, then "Z".
    if bytes.len() < 20 || !text.is_char_boundary(19) || !text.ends_with('Z') {
        return None;
    }
    let (stamp, rest) = text.split_at(19);
    let fraction = &rest[..rest.len() - 1];
    if !(fraction.is_empty() || fraction.starts_with('.') && fraction[1..].bytes().all(|b| b.is_ascii_digit())) {
        return None;
    }
    let punctuation = [(4, b'-'), (7, b'-'), (10, b'T'), (13, b':'), (16, b':')];
    if punctuation.iter().any(|(index, mark)| stamp.as_bytes()[*index] != *mark) {
        return None;
    }
    let number = |from: usize, to: usize| stamp.get(from..to)?.parse::<u32>().ok();
    let date = Date::from_calendar_date(
        number(0, 4)? as i32,
        Month::try_from(number(5, 7)? as u8).ok()?,
        number(8, 10)? as u8,
    )
    .ok()?;
    let time = Time::from_hms(number(11, 13)? as u8, number(14, 16)? as u8, number(17, 19)? as u8).ok()?;
    Some(PrimitiveDateTime::new(date, time).assume_utc().unix_timestamp())
}

/// A time as GitHub writes it.
pub(crate) fn written(time: OffsetDateTime) -> String {
    format!(
        "{:04}-{:02}-{:02}T{:02}:{:02}:{:02}Z",
        time.year(),
        u8::from(time.month()),
        time.day(),
        time.hour(),
        time.minute(),
        time.second()
    )
}

/// The time `days` before `now`, as GitHub writes it.
pub(crate) fn days_before(now: OffsetDateTime, days: i64) -> String {
    written(now - time::Duration::days(days))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_time_github_wrote_is_read_to_the_second() {
        // 1 January 2026 is 1,767,225,600. 27 November is 330 days on.
        assert_eq!(epoch("2026-01-01T00:00:00Z"), Some(1_767_225_600));
        assert_eq!(epoch("2026-11-27T12:34:56Z"), Some(1_767_225_600 + 330 * 86_400 + 45_296));
    }

    #[test]
    fn a_time_the_library_wrote_is_read_without_its_fraction() {
        assert_eq!(epoch("2026-01-01T00:00:00.250Z"), Some(1_767_225_600));
    }

    #[test]
    fn what_is_not_a_time_is_not_read_as_one() {
        for text in ["", "yesterday", "2026-01-01", "2026-13-01T00:00:00Z", "2026-01-01T00:00:00+01:00", "2026-01-01 00:00:00Z", "2026-01-01T00:00:00.xZ", "2026-01-01T00:00:0éZ"] {
            assert_eq!(epoch(text), None, "{text}");
        }
    }

    #[test]
    fn thirty_days_before_a_day_in_november_is_in_october() {
        let now = OffsetDateTime::from_unix_timestamp(1_767_225_600 + 330 * 86_400 + 45_296).unwrap();
        assert_eq!(days_before(now, 30), "2026-10-28T12:34:56Z");
        assert_eq!(written(now), "2026-11-27T12:34:56Z");
    }
}
