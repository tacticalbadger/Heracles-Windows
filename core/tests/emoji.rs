//! The emoji a person can choose: Unicode's whole list, and finding one in it.

use heracles_core::{Emoji, EmojiGroup, emoji_library, emoji_search, emoji_version};
use std::collections::HashSet;

fn all() -> Vec<Emoji> {
    emoji_library().into_iter().flat_map(|group| group.emoji).collect()
}

fn find(text: &str) -> Emoji {
    all().into_iter().find(|emoji| emoji.text == text).unwrap_or_else(|| panic!("{text} is not in the library"))
}

fn texts(found: &[Emoji]) -> Vec<&str> {
    found.iter().map(|emoji| emoji.text.as_str()).collect()
}

fn is_tone(c: char) -> bool {
    ('\u{1F3FB}'..='\u{1F3FF}').contains(&c)
}

#[test]
fn the_groups_are_unicodes_in_its_order() {
    let names: Vec<String> = emoji_library().into_iter().map(|group| group.name).collect();
    assert_eq!(
        names,
        [
            "Smileys & Emotion",
            "People & Body",
            "Animals & Nature",
            "Food & Drink",
            "Travel & Places",
            "Activities",
            "Objects",
            "Symbols",
            "Flags",
        ]
    );
}

#[test]
fn it_is_the_whole_list() {
    // Every emoji Unicode lists is here: as a choice, as one of a choice's
    // five skin tones, or as one of its pairings of two.
    let all = all();
    let sequences: usize = all.iter().map(|emoji| 1 + emoji.tones.len() + emoji.mixed_tones.len()).sum();
    assert_eq!(sequences, heracles_core::emoji_sequence_count() as usize);
    assert!(sequences >= 3_963, "{sequences} emoji: fewer than Emoji 18.0 had");
    assert!(all.len() >= 1_923, "{} choices: fewer than Emoji 18.0 had", all.len());
    let version: f32 = emoji_version().parse().expect("the version is a number");
    assert!(version >= 18.0);
}

#[test]
fn no_emoji_is_there_twice_and_none_is_empty() {
    let mut seen = HashSet::new();
    for emoji in all() {
        assert!(!emoji.name.is_empty(), "{} has no name", emoji.text);
        assert!(emoji.since.parse::<f32>().is_ok(), "{}: {:?} is not a version", emoji.text, emoji.since);
        for text in std::iter::once(&emoji.text).chain(&emoji.tones).chain(&emoji.mixed_tones) {
            assert!(!text.is_empty() && !text.contains(char::is_whitespace), "{:?} in {}", text, emoji.name);
            assert!(seen.insert(text.clone()), "{text} is listed twice");
        }
    }
}

#[test]
fn a_choice_has_no_skin_tone_and_its_tones_have() {
    for emoji in all() {
        assert!(!emoji.text.chars().any(is_tone), "{} is a skin tone, listed as a choice", emoji.name);
        assert!(emoji.tones.is_empty() || emoji.tones.len() == 5, "{} has {} tones", emoji.name, emoji.tones.len());
        assert!(
            emoji.mixed_tones.is_empty() || (emoji.mixed_tones.len() == 20 && emoji.tones.len() == 5),
            "{} has {} pairings",
            emoji.name,
            emoji.mixed_tones.len()
        );
        for tone in emoji.tones.iter().chain(&emoji.mixed_tones) {
            assert!(tone.chars().any(is_tone), "{tone} of {} has no skin tone in it", emoji.name);
        }
    }
}

#[test]
fn the_first_is_the_grinning_face() {
    let library = emoji_library();
    let first = &library[0].emoji[0];
    assert_eq!(first.text, "😀");
    assert_eq!(first.name, "grinning face");
    assert_eq!(first.since, "1.0");
    assert!(first.keywords.iter().any(|word| word == "happy"));
    assert!(first.tones.is_empty() && first.mixed_tones.is_empty());
}

#[test]
fn a_hand_comes_in_five_tones_light_to_dark() {
    assert_eq!(find("👋").tones, ["👋🏻", "👋🏼", "👋🏽", "👋🏾", "👋🏿"]);
    assert!(find("👋").mixed_tones.is_empty());
}

#[test]
fn two_people_come_in_five_tones_and_twenty_pairings() {
    let holding = find("🧑‍🤝‍🧑");
    assert_eq!(holding.tones[0], "🧑🏻‍🤝‍🧑🏻");
    assert_eq!(holding.mixed_tones.len(), 20);
    assert_eq!(holding.mixed_tones[0], "🧑🏻‍🤝‍🧑🏼");
    // A handshake in two tones is spelled as two hands, and is still the
    // handshake's. So is a kiss between two people in two tones.
    assert_eq!(find("🤝").mixed_tones[0], "🫱🏻‍🫲🏼");
    assert_eq!(find("💏").mixed_tones[0], "🧑🏻‍❤️‍💋‍🧑🏼");
    assert_eq!(find("👩‍❤️‍💋‍👨").mixed_tones.len(), 20);
}

#[test]
fn what_is_stored_is_the_fully_qualified_form() {
    // With the selector that says "draw this as a picture", where Unicode
    // asks for one.
    assert_eq!(find("❤️").text.chars().collect::<Vec<_>>(), ['\u{2764}', '\u{FE0F}']);
    assert_eq!(find("❤️").name, "red heart");
    assert_eq!(find("#️⃣").name, "keycap: #");
    assert_eq!(find("🇫🇷").name, "flag: France");
    assert!(emoji_library().last().unwrap().emoji.iter().any(|emoji| emoji.text == "🏴󠁧󠁢󠁷󠁬󠁳󠁿"));
}

#[test]
fn the_parts_emoji_are_built_from_are_not_choices() {
    // Skin tones and hair by themselves: Unicode's Component group.
    let all = all();
    for part in ["🏻", "🏿", "🦰", "🦳"] {
        assert!(!all.iter().any(|emoji| emoji.text == part), "{part} is offered");
    }
}

#[test]
fn nothing_is_found_for_nothing() {
    assert!(emoji_search(String::new()).is_empty());
    assert!(emoji_search("   ".into()).is_empty());
    assert!(emoji_search("qqqzzz".into()).is_empty());
    assert!(emoji_search("...".into()).is_empty());
}

#[test]
fn an_emoji_is_found_by_the_start_of_a_word_of_its_name() {
    assert_eq!(texts(&emoji_search("grinning face".into()))[0], "😀");
    assert_eq!(texts(&emoji_search("GRIN".into()))[0], "😀");
    assert!(texts(&emoji_search("fac".into())).contains(&"😀"));
    // Not by the middle of a word.
    assert!(!texts(&emoji_search("inning".into())).contains(&"😀"));
}

#[test]
fn a_name_that_begins_with_what_was_typed_comes_first() {
    let found = emoji_search("red heart".into());
    assert_eq!(found[0].text, "❤️");
    let hearts = emoji_search("heart".into());
    assert!(hearts[0].name.starts_with("heart"), "{} is first", hearts[0].name);
    assert!(texts(&hearts).contains(&"❤️"));
    assert!(texts(&hearts).contains(&"😍"), "heart-eyes is found by the heart in it");
}

#[test]
fn an_emoji_is_found_by_its_other_words_after_those_found_by_name() {
    // No emoji is called happy. Several are found by it.
    let happy = emoji_search("happy".into());
    assert!(texts(&happy).contains(&"😀"));
    assert!(happy.iter().all(|emoji| !emoji.name.contains("happy")));
    // "wave" is a word of the water wave's name, and only another word
    // for the waving hand.
    let wave = texts(&emoji_search("wave".into())).into_iter().map(str::to_string).collect::<Vec<_>>();
    let water = wave.iter().position(|text| text == "🌊").expect("the water wave");
    let hand = wave.iter().position(|text| text == "👋").expect("the waving hand");
    assert!(water < hand);
}

#[test]
fn every_word_typed_has_to_fit() {
    let found = emoji_search("flag fra".into());
    assert_eq!(texts(&found), ["🇫🇷"]);
    assert!(emoji_search("flag qqq".into()).is_empty());
}

#[test]
fn a_name_is_found_without_its_accents() {
    assert!(texts(&emoji_search("pinata".into())).contains(&"🪅"));
    assert!(texts(&emoji_search("piñata".into())).contains(&"🪅"));
    assert!(texts(&emoji_search("cote".into())).contains(&"🇨🇮"));
}

#[test]
fn an_emoji_typed_finds_itself() {
    assert_eq!(texts(&emoji_search("😀".into())), ["😀"]);
    // In a skin tone, the choice it is a tone of.
    assert_eq!(texts(&emoji_search("👋🏽".into())), ["👋"]);
    assert_eq!(texts(&emoji_search("🫱🏻‍🫲🏼".into())), ["🤝"]);
    // With or without the selector that asks for a picture.
    assert_eq!(texts(&emoji_search("\u{2764}".into())), ["❤️"]);
    assert_eq!(texts(&emoji_search(" ❤️ ".into())), ["❤️"]);
}

#[test]
fn nothing_is_found_twice() {
    for query in ["heart", "face", "flag", "s", "hand wave"] {
        let found = emoji_search(query.into());
        let unique: HashSet<&str> = texts(&found).into_iter().collect();
        assert_eq!(unique.len(), found.len(), "{query}");
    }
}

#[test]
fn a_group_is_a_record_the_app_can_hold() {
    let group: EmojiGroup = emoji_library().remove(0);
    assert_eq!(group.clone(), group);
    assert!(group.emoji.len() > 100);
}
