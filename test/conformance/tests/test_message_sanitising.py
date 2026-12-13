"""Failure-message sanitising: no bodies, identifiers or tokens reach the report."""

from report import sanitise_message

UUID = "3f2504e0-4f89-41d3-9a0c-0305e82c3301"


def test_given_uuid_in_message_when_sanitised_then_uuid_is_replaced():
    assert sanitise_message(f"EHR {UUID} not found") == "EHR <uuid> not found"


def test_given_version_uid_in_message_when_sanitised_then_whole_uid_is_replaced():
    message = f"Version {UUID}::ignixa-openehr-cnf::2 is missing"

    assert sanitise_message(message) == "Version <version-uid> is missing"


def test_given_version_uid_with_system_id_containing_dots_when_sanitised_then_uid_is_replaced():
    assert sanitise_message(f"{UUID}::tenant.example.org::12") == "<version-uid>"


def test_given_response_body_after_brace_when_sanitised_then_message_is_cut_and_marked():
    message = 'Expected status 201 but got 400: {"error": "patient 12345"}'

    assert sanitise_message(message) == "Expected status 201 but got 400: <body omitted>"


def test_given_array_body_after_bracket_when_sanitised_then_message_is_cut_and_marked():
    assert sanitise_message("Got body [1, 2, 3]") == "Got body <body omitted>"


def test_given_bearer_token_when_sanitised_then_the_token_is_redacted():
    assert sanitise_message("Header Authorization: Bearer abc.def.ghi failed") == "Header Authorization: Bearer <redacted>"


def test_given_basic_credentials_when_sanitised_then_the_credentials_are_redacted():
    assert sanitise_message("Authorization Basic dXNlcjpwYXNz") == "Authorization Basic <redacted>"


def test_given_multi_line_message_when_sanitised_then_only_the_first_line_is_kept():
    assert sanitise_message("first line\nsecond line with secret") == "first line"


def test_given_leading_blank_lines_when_sanitised_then_first_non_blank_line_is_kept():
    assert sanitise_message("\n\n  real message  \nmore") == "real message"


def test_given_irregular_whitespace_when_sanitised_then_whitespace_is_collapsed():
    assert sanitise_message("a   b\t\tc") == "a b c"


def test_given_very_long_message_when_sanitised_then_it_is_truncated_to_300_characters():
    result = sanitise_message("x" * 1000)

    assert len(result) == 300
    assert result.endswith("...")


def test_given_message_of_exactly_300_characters_when_sanitised_then_it_is_unchanged():
    assert sanitise_message("y" * 300) == "y" * 300


def test_given_empty_message_when_sanitised_then_result_is_empty():
    assert sanitise_message("") == ""
