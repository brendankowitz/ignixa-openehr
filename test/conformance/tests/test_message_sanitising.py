"""Failure-message sanitising: no bodies, identifiers or tokens reach the report.

Order: cut bodies, redact tokens, replace identifiers, then collapse whitespace and truncate. Only the first failure
line is ever considered.
"""

import pytest

from report import NO_KEYWORD_MESSAGE, WITHHELD_MESSAGE, count_withheld, publishable_message, sanitise_message

UUID = "3f2504e0-4f89-41d3-9a0c-0305e82c3301"


def test_given_uuid_in_message_when_sanitised_then_uuid_is_replaced():
    assert sanitise_message(f"EHR {UUID} not found") == "EHR <uuid> not found"


def test_given_version_uid_in_message_when_sanitised_then_whole_uid_is_replaced():
    message = f"Version {UUID}::ignixa-openehr-cnf::2 is missing"

    assert sanitise_message(message) == "Version <version-uid> is missing"


def test_given_version_uid_with_system_id_containing_dots_when_sanitised_then_uid_is_replaced():
    assert sanitise_message(f"{UUID}::tenant.example.org::12") == "<version-uid>"


def test_given_placeholders_when_sanitised_then_they_do_not_trigger_the_body_cut():
    assert sanitise_message(f"{UUID} and {UUID}::sys::1 differ") == "<uuid> and <version-uid> differ"


def test_given_response_body_after_brace_when_sanitised_then_message_is_cut_and_marked():
    message = 'Expected status 201 but got 400: {"error": "patient 12345"}'

    assert sanitise_message(message) == "Expected status 201 but got 400: <body omitted>"


def test_given_array_body_after_bracket_when_sanitised_then_message_is_cut_and_marked():
    assert sanitise_message("Got body [1, 2, 3]") == "Got body <body omitted>"


def test_given_xml_body_when_sanitised_then_message_is_cut_at_the_first_angle_bracket():
    message = "Expected 200 but got <?xml version='1.0'?><error>patient 12345</error>"

    assert sanitise_message(message) == "Expected 200 but got <body omitted>"


def test_given_html_body_when_sanitised_then_message_is_cut_at_the_first_angle_bracket():
    assert sanitise_message("Unexpected page: <html><body>secret</body></html>") == "Unexpected page: <body omitted>"


def test_given_short_status_list_when_sanitised_then_it_stays_readable():
    assert sanitise_message("201 is not one of [204]") == "201 is not one of [204]"


def test_given_multi_status_list_when_sanitised_then_it_stays_readable():
    assert sanitise_message("201 is not one of [200, 204]") == "201 is not one of [200, 204]"


def test_given_status_list_followed_by_a_body_when_sanitised_then_the_body_is_still_cut():
    assert sanitise_message('400 is not one of [200, 204]: {"x": 1}') == "400 is not one of [200, 204]: <body omitted>"


def test_given_robot_variable_when_sanitised_then_the_message_is_cut_at_the_brace():
    # Robot prints unresolved variables as ${name}; the generic brace rule cuts there. That is accepted: it loses a
    # little text but can never leak a body that happens to start with a brace.
    assert sanitise_message("Variable '${response.status}' not found") == "Variable '$ <body omitted>"


def test_given_bearer_token_when_sanitised_then_everything_after_it_is_redacted():
    assert sanitise_message("Sent Bearer abc.def.ghi failed") == "Sent Bearer <redacted>"


def test_given_authorization_header_when_sanitised_then_the_rest_of_the_line_is_redacted():
    assert sanitise_message("Header Authorization: Bearer abc.def.ghi failed") == "Header Authorization: <redacted>"


def test_given_basic_credentials_when_sanitised_then_the_credentials_are_redacted():
    assert sanitise_message("Sent Basic dXNlcjpwYXNz") == "Sent Basic <redacted>"


def test_given_token_query_value_when_sanitised_then_the_value_is_redacted():
    assert sanitise_message("GET /x?access_token=abc123 failed") == "GET /x?access_token=<redacted> failed"


def test_given_plain_token_assignment_when_sanitised_then_the_value_is_redacted():
    assert sanitise_message("token=abc and id_token=def and refresh_token=ghi") == (
        "token=<redacted> and id_token=<redacted> and refresh_token=<redacted>"
    )


def test_given_multi_line_message_when_sanitised_then_only_the_first_line_is_kept():
    assert sanitise_message("Several failures occurred:\n\n1) cause with secret") == "Several failures occurred:"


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


# --- allow-list: only recognised safe shapes are published ------------------------------------------------------


@pytest.mark.parametrize(
    "message",
    [
        "400 != 201",
        "201 is not one of [204]",
        "422 is not one of [200, 201]",
        "DIFF DETECTED!",
        "Several failures occurred:",
        "Parent suite setup failed:",
        "Suite setup failed:",
        "Suite teardown failed:",
        "Placeholder - no impact on CI!",
        # The closed list of name-bearing messages seen in a full run.
        "Resolving variable '${body['uid']['value']}' failed: KeyError: 'uid'",
    ],
)
def test_given_a_recognised_safe_shape_when_published_then_it_is_kept_verbatim(message):
    assert publishable_message(message) == message


@pytest.mark.parametrize(
    ("message", "published"),
    [
        ("No keyword with name 'Some Missing Keyword' found.", "No keyword with name <withheld> found."),
        ("No keyword with name 'Patient John Smith' found.", "No keyword with name <withheld> found."),
        (f"No keyword with name '{UUID}' found.", "No keyword with name <withheld> found."),
        ("No keyword with name 'Bearer abc.def' found.", "No keyword with name <withheld> found."),
        # Names are a closed list: an unknown name is withheld even when it looks harmless.
        ("Expected property 'response body ehr_status uid value' was not found.", "Expected property <withheld> was not found."),
        ("Expected property 'response body patient_smith_1958' was not found.", "Expected property <withheld> was not found."),
        ("Expected property 'a{b}' was not found.", "Expected property <withheld> was not found."),
        (f"Expected property 'response body {UUID}' was not found.", "Expected property <withheld> was not found."),
        (
            "Resolving variable '${response.status}' failed: Variable '${response}' not found.",
            "Resolving variable <withheld> failed: Variable <withheld> not found.",
        ),
        (
            f"Resolving variable '${{{UUID}}}' failed: Variable '${{{UUID}}}' not found.",
            "Resolving variable <withheld> failed: Variable <withheld> not found.",
        ),
        (
            "Resolving variable '${body['patient_john_smith']}' failed: KeyError: 'patient_john_smith'",
            "Resolving variable <withheld> failed: KeyError: <withheld>",
        ),
        (
            "Resolving variable '${body['uid']['value']}' failed: KeyError: 'value'",  # known variable, other key
            "Resolving variable <withheld> failed: KeyError: <withheld>",
        ),
        ("Resolving variable '${body[0]}' failed: KeyError: 0", "Resolving variable <withheld> failed: KeyError: <withheld>"),
    ],
)
def test_given_a_name_bearing_message_with_an_unknown_name_when_published_then_only_the_name_is_withheld(
    message, published
):
    assert publishable_message(message) == published
    assert NO_KEYWORD_MESSAGE == "No keyword with name <withheld> found."

def test_given_a_safe_shape_on_the_first_line_when_published_then_later_lines_are_dropped():
    assert publishable_message("Several failures occurred:\n\n1) secret cause") == "Several failures occurred:"


@pytest.mark.parametrize(
    "message",
    [
        "Expected 200 but got the patient record for John Smith",  # plain-text body
        "token: abc",
        "[200, 201, {",  # array body
        '{"error": "x"}',
        "<html>secret</html>",
        "400 != 201 and more text",  # not anchored
        "Expected property 'a' was not found. extra",
        "Resolving variable '${a}' failed: Variable '${b}' not found. extra",
        "No keyword with name 'x' found. extra",
    ],
)
def test_given_an_unrecognised_shape_when_published_then_a_fixed_text_replaces_it(message):
    assert publishable_message(message) == WITHHELD_MESSAGE


def test_given_an_empty_message_when_published_then_it_stays_empty():
    assert publishable_message("") == ""


def test_given_withheld_messages_when_counted_then_only_the_fixed_text_counts():
    report = {"suites": [{"tests": [{"message": WITHHELD_MESSAGE}, {"message": "400 != 201"}, {"message": WITHHELD_MESSAGE}]}]}

    assert count_withheld(report) == 2
