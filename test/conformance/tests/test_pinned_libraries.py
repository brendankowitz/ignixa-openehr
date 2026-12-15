"""Regression tests for the pinned third-party Robot libraries the upstream suites depend on.

These run without a server. Each one fails if the pin in requirements.txt is moved to the version that broke it.
"""

import json
from datetime import timedelta

from JSONLibrary import JSONLibrary
from requests.models import Response
from REST import REST


def test_given_the_pinned_jsonlibrary_when_a_value_is_updated_then_the_passed_dict_is_mutated_in_place():
    """robotframework-jsonlibrary 0.3.1 updates the dict it is given.

    The upstream keyword `create new EHR with subject_id (JSON)` ignores the return value of `Update Value To Json`
    and relies on that. Version 0.5 returns a deep copy instead, so with it this test fails (and the POSTed body
    kept the `__AUTO-GENRATED-BY-TEST__` placeholder subject).
    """
    document = {"subject": {"external_ref": {"id": {"value": "placeholder"}}}}

    JSONLibrary().update_value_to_json(document, "$.subject.external_ref.id.value", "real")

    assert document["subject"]["external_ref"]["id"]["value"] == "real"


def _stubbed_rest_with_list_body(item_count: int) -> REST:
    """A RESTinstance library holding one instance whose response body is a list, built by the library itself."""
    response = Response()
    response.status_code = 200
    response._content = json.dumps(
        [
            {"template_id": f"t{i}", "concept": "c", "archetype_id": "a", "created_timestamp": "2026-01-01T00:00:00Z"}
            for i in range(item_count)
        ]
    ).encode()
    response.headers["Content-Type"] = "application/json"
    response.elapsed = timedelta(milliseconds=5)
    request = {
        "method": "GET", "url": "http://h/x", "scheme": "http", "netloc": "h", "path": "/x", "query": {}, "body": None,
        "data": None, "headers": {}, "proxies": {}, "cert": None, "timeout": [None, None], "allowRedirects": True,
        "sslVerify": True,
    }
    rest = REST()
    rest.instances.append(rest._instantiate(request, response, validate_schema=False))
    return rest


def test_given_a_list_body_when_array_validates_min_and_max_items_then_it_passes():
    _stubbed_rest_with_list_body(16).array("response body", minItems=16, maxItems=16)


def test_given_a_list_body_walked_by_index_when_array_validates_min_and_max_items_then_it_passes():
    """RESTinstance 1.1.0 turns `items` into a list once a keyword has addressed an element by index, which is a
    draft-04 style schema. jsonschema 4.x checks schemas against the 2020-12 metaschema and rejects it ("... is not of
    type 'object', 'boolean'"), so with it this test fails; jsonschema 3.2.0 (pinned) accepts it.
    """
    rest = _stubbed_rest_with_list_body(16)
    rest.object("response body 0")

    rest.array("response body", minItems=16, maxItems=16)
