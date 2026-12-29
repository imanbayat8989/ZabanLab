from __future__ import annotations

import importlib.metadata
import re
from pathlib import Path

import pytest

from app.nlp.adapters.hazm_adapter import HazmWordTokenizerAdapter
from app.nlp.models.token import TokenType
from app.nlp.normalizer import ZWNJ
from app.nlp.tokenizer import PersianTokenizer, split_sentences

NLP_DIR = Path(__file__).resolve().parents[1] / "app" / "nlp"


@pytest.fixture
def tokenizer() -> PersianTokenizer:
    return PersianTokenizer()


def test_zwnj_word_is_one_token_with_code_point_offsets(tokenizer: PersianTokenizer) -> None:
    tokens = tokenizer.tokenize("می\u200cرود به خانه.")

    assert [(token.text, token.type, token.start, token.end) for token in tokens] == [
        ("می\u200cرود", TokenType.word, 0, 6),
        ("به", TokenType.word, 7, 9),
        ("خانه", TokenType.word, 10, 14),
        (".", TokenType.punctuation, 14, 15),
    ]
    assert tokens[0].text.count(ZWNJ) == 1


def test_persian_punctuation_is_split_into_punctuation_tokens(tokenizer: PersianTokenizer) -> None:
    tokens = tokenizer.tokenize("سلام، دنیا! این یک آزمایش است؟")

    assert [token.text for token in tokens] == [
        "سلام",
        "،",
        "دنیا",
        "!",
        "این",
        "یک",
        "آزمایش",
        "است",
        "؟",
    ]
    assert [token.type for token in tokens if token.text in "،!؟"] == [
        TokenType.punctuation,
        TokenType.punctuation,
        TokenType.punctuation,
    ]


def test_mixed_persian_english_sentence(tokenizer: PersianTokenizer) -> None:
    tokens = tokenizer.tokenize("من در دانشگاه تهران Python کار می\u200cکنم.")

    assert [(token.text, token.type) for token in tokens] == [
        ("من", TokenType.word),
        ("در", TokenType.word),
        ("دانشگاه", TokenType.word),
        ("تهران", TokenType.word),
        ("Python", TokenType.word),
        ("کار", TokenType.word),
        ("می\u200cکنم", TokenType.word),
        (".", TokenType.punctuation),
    ]


def test_urls_emails_emojis_mentions_and_hashtags_are_single_tokens(
    tokenizer: PersianTokenizer,
) -> None:
    tokens = tokenizer.tokenize(
        "ایمیل من ali@example.com و سایت https://example.org/a?x=1 است 😊 @user #هشتگ"
    )

    assert [(token.text, token.type) for token in tokens] == [
        ("ایمیل", TokenType.word),
        ("من", TokenType.word),
        ("ali@example.com", TokenType.email),
        ("و", TokenType.word),
        ("سایت", TokenType.word),
        ("https://example.org/a?x=1", TokenType.url),
        ("است", TokenType.word),
        ("😊", TokenType.emoji),
        ("@user", TokenType.mention),
        ("#هشتگ", TokenType.hashtag),
    ]


def test_adjacent_emoji_is_not_merged_into_word_and_zwj_emoji_stays_one_token(
    tokenizer: PersianTokenizer,
) -> None:
    tokens = tokenizer.tokenize("خوشحال😊 و خانواده 👨\u200d👩\u200d👧 هستند.")

    assert [(token.text, token.type) for token in tokens] == [
        ("خوشحال", TokenType.word),
        ("😊", TokenType.emoji),
        ("و", TokenType.word),
        ("خانواده", TokenType.word),
        ("👨\u200d👩\u200d👧", TokenType.emoji),
        ("هستند", TokenType.word),
        (".", TokenType.punctuation),
    ]


def test_numbers_decimals_and_dates(tokenizer: PersianTokenizer) -> None:
    tokens = tokenizer.tokenize("قیمت ۱۲۳ ریال و 3.14 و 2026-12-24 است.")

    assert [(token.text, token.type) for token in tokens] == [
        ("قیمت", TokenType.word),
        ("۱۲۳", TokenType.number),
        ("ریال", TokenType.word),
        ("و", TokenType.word),
        ("3.14", TokenType.number),
        ("و", TokenType.word),
        ("2026", TokenType.number),
        ("-", TokenType.punctuation),
        ("12", TokenType.number),
        ("-", TokenType.punctuation),
        ("24", TokenType.number),
        ("است", TokenType.word),
        (".", TokenType.punctuation),
    ]


def test_offsets_are_code_points_and_indices_are_contiguous(tokenizer: PersianTokenizer) -> None:
    text = "  کتاب\u200cها، Python و 👨\u200d👩\u200d👧 در https://example.org/a?x=1 هستند!  "
    tokens = tokenizer.tokenize(text)

    assert tokens
    previous_end = 0
    for index, token in enumerate(tokens):
        assert token.index == index
        assert token.start >= previous_end
        assert token.end > token.start
        assert text[token.start : token.end] == token.text
        previous_end = token.end

    covered = "".join(text[token.start : token.end] for token in tokens)
    assert covered == "".join(text.split())


def test_trailing_url_punctuation_stays_a_punctuation_token(tokenizer: PersianTokenizer) -> None:
    tokens = tokenizer.tokenize("سایت https://example.org/a?x=1، خوب است.")

    assert [(token.text, token.type) for token in tokens[:3]] == [
        ("سایت", TokenType.word),
        ("https://example.org/a?x=1", TokenType.url),
        ("،", TokenType.punctuation),
    ]


def test_empty_and_whitespace_only_text_has_no_tokens(tokenizer: PersianTokenizer) -> None:
    assert tokenizer.tokenize("") == []
    assert tokenizer.tokenize("   \t\n  ") == []


def test_tokenizer_metadata_records_implementation_and_pinned_version(
    tokenizer: PersianTokenizer,
) -> None:
    metadata = tokenizer.metadata

    assert metadata.implementation == "hazm"
    assert metadata.version == importlib.metadata.version("hazm") == "0.12.1"
    assert metadata.adapterVersion == "1"


def test_hazm_adapter_only_module_imports_hazm_or_fastapi() -> None:
    for path in NLP_DIR.rglob("*.py"):
        if path.name == "hazm_adapter.py":
            continue
        source = path.read_text(encoding="utf-8")
        assert not re.search(r"^\s*(?:from|import)\s+hazm\b", source, re.MULTILINE), path
        assert not re.search(r"^\s*(?:from|import)\s+fastapi\b", source, re.MULTILINE), path


@pytest.mark.parametrize(
    ("text", "expected_count"),
    [
        ("جمله اول است. جمله دوم است؟ بله!", 3),
        ("سایت https://example.org/a?x=1 است.", 1),
        ("قیمت ۳.۱۴ و 3.14 است.", 1),
        ("خط اول\nخط دوم", 2),
        ("او رفت... و برگشت.", 2),
        ("", 0),
        ("   ", 0),
    ],
)
def test_sentence_split_heuristic(text: str, expected_count: int) -> None:
    assert len(split_sentences(text)) == expected_count
