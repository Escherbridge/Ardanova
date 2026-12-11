"""AST redaction gate and behavioral error-safety tests for ardanova-ai-client."""

from __future__ import annotations

import ast
import importlib
import importlib.util
import logging
from pathlib import Path
import sys
from types import ModuleType, SimpleNamespace
from unittest.mock import AsyncMock, MagicMock, patch

from fastapi import HTTPException
import httpx
from pydantic import BaseModel
import pytest

AI_ROOT = Path(__file__).resolve().parents[1]
SRC_ROOT = AI_ROOT / "src"

if str(AI_ROOT) not in sys.path:
    sys.path.insert(0, str(AI_ROOT))

LOG_METHODS = {"debug", "info", "warning", "error", "critical", "exception", "log"}


def _is_safe_type_name(node: ast.AST, tainted_names: set[str]) -> bool:
    return (
        isinstance(node, ast.Attribute)
        and node.attr == "__name__"
        and isinstance(node.value, ast.Call)
        and isinstance(node.value.func, ast.Name)
        and node.value.func.id == "type"
        and len(node.value.args) == 1
        and isinstance(node.value.args[0], ast.Name)
        and node.value.args[0].id in tainted_names
    )


def _is_safe_exc_scalar(node: ast.AST, tainted_names: set[str]) -> bool:
    return (
        isinstance(node, ast.Attribute)
        and node.attr == "status_code"
        and isinstance(node.value, ast.Attribute)
        and node.value.attr == "response"
        and isinstance(node.value.value, ast.Name)
        and node.value.value.id in tainted_names
    )


def _is_logger_call(call: ast.Call) -> bool:
    return (
        isinstance(call.func, ast.Attribute)
        and call.func.attr in LOG_METHODS
        and (
            (isinstance(call.func.value, ast.Name) and "log" in call.func.value.id.lower())
            or (isinstance(call.func.value, ast.Attribute) and "log" in call.func.value.attr.lower())
        )
    )


def _exposes_tainted_or_response_text(node: ast.AST, tainted_names: set[str]) -> bool:
    if _is_safe_type_name(node, tainted_names) or _is_safe_exc_scalar(node, tainted_names):
        return False
    if isinstance(node, ast.Name) and node.id in tainted_names:
        return True
    if isinstance(node, ast.Attribute) and node.attr in {"text", "content"}:
        base = node.value
        base_name = (
            base.id
            if isinstance(base, ast.Name)
            else base.attr
            if isinstance(base, ast.Attribute)
            else ""
        )
        if base_name.lower() in {"r", "res"} or "resp" in base_name.lower() or base_name in tainted_names:
            return True
    if isinstance(node, ast.Call) and isinstance(node.func, ast.Attribute) and node.func.attr in {"format_exc", "print_exc", "exc_info"}:
        return True
    if isinstance(node, ast.JoinedStr):
        return any(
            _exposes_tainted_or_response_text(v.value, tainted_names)
            for v in node.values
            if isinstance(v, ast.FormattedValue)
        )
    for child in ast.iter_child_nodes(node):
        if _exposes_tainted_or_response_text(child, tainted_names):
            return True
    return False


def _scan_ai_source(source: str, filename: str) -> list[str]:
    tree = ast.parse(source, filename=filename)
    violations: list[str] = []
    for node in ast.walk(tree):
        if isinstance(node, ast.ExceptHandler):
            tainted: set[str] = {node.name} if node.name else set()
            for stmt in node.body:
                for sub in ast.walk(stmt):
                    if isinstance(sub, ast.Assign) and _exposes_tainted_or_response_text(sub.value, tainted):
                        for tgt in sub.targets:
                            if isinstance(tgt, ast.Name):
                                tainted.add(tgt.id)
                    elif isinstance(sub, ast.Call):
                        if _is_logger_call(sub):
                            if isinstance(sub.func, ast.Attribute) and sub.func.attr == "exception":
                                violations.append(f"{filename}:{sub.lineno}: {ast.unparse(sub)}")
                                continue
                            has_exc_info = any(
                                kw.arg == "exc_info"
                                and isinstance(kw.value, ast.Constant)
                                and bool(kw.value.value)
                                for kw in sub.keywords
                            )
                            if has_exc_info:
                                violations.append(f"{filename}:{sub.lineno}: {ast.unparse(sub)}")
                                continue
                        if sub.func and (
                            (isinstance(sub.func, ast.Name) and sub.func.id == "print")
                            or _is_logger_call(sub)
                        ):
                            for arg in [*sub.args, *(kw.value for kw in sub.keywords)]:
                                if _exposes_tainted_or_response_text(arg, tainted):
                                    violations.append(f"{filename}:{sub.lineno}: {ast.unparse(sub)}")
                                    break
                    elif isinstance(sub, ast.Return) and sub.value is not None:
                        if _exposes_tainted_or_response_text(sub.value, tainted):
                            violations.append(f"{filename}:{sub.lineno}: {ast.unparse(sub)}")
                    elif isinstance(sub, ast.Raise) and sub.exc is not None:
                        if _exposes_tainted_or_response_text(sub.exc, tainted):
                            violations.append(f"{filename}:{sub.lineno}: {ast.unparse(sub)}")
    return violations


def test_no_raw_exception_or_response_text_exposed_in_ai_client():
    violations: list[str] = []
    for py_file in sorted(SRC_ROOT.rglob("*.py")):
        rel = str(py_file.relative_to(SRC_ROOT))
        violations.extend(_scan_ai_source(py_file.read_text(encoding="utf-8"), rel))
    assert violations == [], "Raw exceptions/response bodies exposed:\n" + "\n".join(violations)


def test_ast_gate_catches_logger_exception_exc_info_aliases_and_bare_except():
    bad = """
try:
    call_upstream()
except Exception:
    logger.exception("static exception msg")
except RuntimeError as e:
    logger.error("boom", exc_info=True)
    msg = str(e)
    return msg
except httpx.HTTPError as err:
    body = r.text
    print(body)
    logger.error("ok: %s", type(err).__name__)
"""
    hits = _scan_ai_source(bad, "synthetic.py")
    assert any("logger.exception" in h for h in hits)
    assert any("exc_info=True" in h for h in hits)
    assert any("return msg" in h for h in hits)
    assert any("print(body)" in h for h in hits)
    assert not any("type(err).__name__" in h for h in hits)


def _install_stub_module(monkeypatch, name: str, attrs: dict[str, object]) -> ModuleType:
    mod = ModuleType(name)
    for k, v in attrs.items():
        setattr(mod, k, v)
    monkeypatch.setitem(sys.modules, name, mod)
    return mod


def _import_with_teardown(request: pytest.FixtureRequest, mod_name: str):
    before = set(sys.modules.keys())

    def _cleanup() -> None:
        for k in set(sys.modules.keys()) - before:
            if k == "src" or k.startswith("src."):
                sys.modules.pop(k, None)

    request.addfinalizer(_cleanup)
    return importlib.import_module(mod_name)


def _load_routes_with_failing_workflows(request: pytest.FixtureRequest, monkeypatch: pytest.MonkeyPatch, exc: Exception):
    failing_graph = SimpleNamespace(ainvoke=AsyncMock(side_effect=exc))
    if importlib.util.find_spec("langgraph") is None or importlib.util.find_spec("crewai") is None:
        pkg = _install_stub_module(monkeypatch, "src.workflows", {"__path__": []})
        pitch_mod = _install_stub_module(
            monkeypatch,
            "src.workflows.pitch_generation",
            {"deck_only_graph": failing_graph, "pitch_generation_graph": failing_graph},
        )
        analysis_mod = _install_stub_module(
            monkeypatch,
            "src.workflows.project_analysis",
            {"project_analysis_graph": failing_graph},
        )
        pkg.pitch_generation = pitch_mod
        pkg.project_analysis = analysis_mod
        monkeypatch.delitem(sys.modules, "src.api.routes", raising=False)
        return _import_with_teardown(request, "src.api.routes")

    routes = _import_with_teardown(request, "src.api.routes")
    monkeypatch.setattr(routes, "project_analysis_graph", failing_graph)
    monkeypatch.setattr(routes, "pitch_generation_graph", failing_graph)
    monkeypatch.setattr(routes, "deck_only_graph", failing_graph)
    return routes


def _load_tools_module(request: pytest.FixtureRequest, monkeypatch: pytest.MonkeyPatch, rel_module: str):
    if importlib.util.find_spec("crewai") is None:
        class _StubBaseTool(BaseModel):
            name: str = ""
            description: str = ""

        crewai_pkg = _install_stub_module(monkeypatch, "crewai", {"__path__": []})
        tools_mod = _install_stub_module(monkeypatch, "crewai.tools", {"BaseTool": _StubBaseTool})
        crewai_pkg.tools = tools_mod

        if "src" not in sys.modules:
            _install_stub_module(monkeypatch, "src", {"__path__": [str(SRC_ROOT)]})
        _install_stub_module(monkeypatch, "src.core", {"__path__": [str(SRC_ROOT / "core")]})
        _install_stub_module(monkeypatch, "src.core.tools", {"__path__": [str(SRC_ROOT / "core" / "tools")]})
        if "src.mcp" not in sys.modules:
            _install_stub_module(monkeypatch, "src.mcp", {"__path__": [str(SRC_ROOT / "mcp")]})
    monkeypatch.delitem(sys.modules, rel_module, raising=False)
    return _import_with_teardown(request, rel_module)


@pytest.mark.asyncio
async def test_ai_routes_redact_exception_details_and_log_type_only(request, monkeypatch, caplog):
    routes = _load_routes_with_failing_workflows(request, monkeypatch, RuntimeError("SECRET_LLM_KEY_sk_999"))

    calls = [
        (
            routes.analyze_project,
            routes.ProjectAnalysisRequest(
                project_id="p-1",
                title="Solar Commons",
                problem_statement="Grid losses",
                solution="Microgrid",
                category="Energy",
            ),
            "Project analysis workflow failed.",
        ),
        (
            routes.generate_pitch,
            routes.PitchGenerateRequest(prompt="Neighborhood microgrid pitch", user_id="u-1"),
            "Pitch generation workflow failed.",
        ),
        (
            routes.enhance_pitch,
            routes.PitchEnhanceRequest(prompt="Neighborhood microgrid enhance", user_id="u-1"),
            "Pitch enhancement workflow failed.",
        ),
        (
            routes.generate_deck,
            routes.PitchDeckRequest(title="Solar Commons Deck"),
            "Deck generation workflow failed.",
        ),
    ]

    with caplog.at_level(logging.ERROR, logger="src.api.routes"):
        for handler, req, expected_detail in calls:
            caplog.clear()
            with pytest.raises(HTTPException) as exc_info:
                await handler(req)
            assert exc_info.value.status_code == 500
            assert exc_info.value.detail == expected_detail
            assert "SECRET_LLM_KEY_sk_999" not in str(exc_info.value.detail)
            assert "RuntimeError" in caplog.text
            assert "SECRET_LLM_KEY_sk_999" not in caplog.text


def test_gamma_tools_redact_errors_and_reject_path_traversal(request, monkeypatch, caplog):
    gamma_mod = _load_tools_module(request, monkeypatch, "src.core.tools.gamma_tool")
    status_tool = gamma_mod.GammaStatusTool(api_key="test-gamma-key")

    with patch.object(gamma_mod.httpx, "Client") as mock_client_cls:
        assert status_tool._run("../secret-path") == "Invalid Gamma generation ID."
        assert status_tool._run("bad/id?x=1") == "Invalid Gamma generation ID."
        mock_client_cls.assert_not_called()

    gen_tool = gamma_mod.GammaGenerateTool(api_key="test-gamma-key")

    # Missing or path-traversal generationId returned by upstream never echoes body or polls
    for upstream_payload in ({"secretField": "SECRET_UPSTREAM_JSON_001"}, {"generationId": "../evil-path"}):
        bad_id_resp = httpx.Response(
            200,
            request=httpx.Request("POST", "https://public-api.gamma.app/v1.0/generations"),
            json=upstream_payload,
        )
        post_client = MagicMock()
        post_client.__enter__.return_value = post_client
        post_client.post.return_value = bad_id_resp
        with patch.object(gamma_mod.httpx, "Client", return_value=post_client):
            out = gen_tool._run("Build pitch")
        assert out == "Error: No valid generation ID returned."
        assert "SECRET_UPSTREAM_JSON_001" not in out
        post_client.get.assert_not_called()

    # HTTPStatusError with secret body on 400 and 500
    for status_code in (400, 500):
        resp = httpx.Response(
            status_code,
            request=httpx.Request("POST", "https://public-api.gamma.app/v1.0/generations"),
            text="SECRET_GAMMA_BODY_123",
        )
        post_client = MagicMock()
        post_client.__enter__.return_value = post_client
        post_client.post.side_effect = httpx.HTTPStatusError("upstream err", request=resp.request, response=resp)

        with caplog.at_level(logging.WARNING, logger="src.core.tools.gamma_tool"):
            caplog.clear()
            with patch.object(gamma_mod.httpx, "Client", return_value=post_client):
                out = gen_tool._run("Build pitch")
        assert "SECRET_GAMMA_BODY_123" not in out
        assert "SECRET_GAMMA_BODY_123" not in caplog.text

    # Generic RuntimeError in generate and status tools
    err_client = MagicMock()
    err_client.__enter__.return_value = err_client
    err_client.post.side_effect = RuntimeError("SECRET_GAMMA_ERR_456")
    err_client.get.side_effect = RuntimeError("SECRET_STATUS_ERR_789")

    with caplog.at_level(logging.WARNING, logger="src.core.tools.gamma_tool"):
        caplog.clear()
        with patch.object(gamma_mod.httpx, "Client", return_value=err_client):
            gen_out = gen_tool._run("Build pitch")
        assert gen_out == "Gamma API request failed."
        assert "RuntimeError" in caplog.text
        assert "SECRET_GAMMA_ERR_456" not in caplog.text

        caplog.clear()
        with patch.object(gamma_mod.httpx, "Client", return_value=err_client):
            status_out = status_tool._run("gen_123")
        assert status_out == "Gamma status check failed."
        assert "RuntimeError" in caplog.text
        assert "SECRET_STATUS_ERR_789" not in caplog.text


def test_mcp_tool_redacts_invalid_json_and_runtime_errors(request, monkeypatch, caplog):
    mcp_mod = _load_tools_module(request, monkeypatch, "src.core.tools.mcp_tool")
    client = SimpleNamespace(call_tool=AsyncMock(side_effect=RuntimeError("SECRET_MCP_ERR_321")))
    tool = mcp_mod.MCPTool(
        name="mcp_project_get_by_id",
        description="Get project",
        mcp_tool_name="project_get_by_id",
        mcp_client=client,
    )

    bad_json_out = tool._run("{SECRET_RAW_ARG")
    assert bad_json_out == "Error: Invalid JSON arguments."
    assert "SECRET_RAW_ARG" not in bad_json_out

    with caplog.at_level(logging.WARNING, logger="src.core.tools.mcp_tool"):
        caplog.clear()
        err_out = tool._run('{"id": "1"}')
    assert err_out == "MCP tool 'project_get_by_id' is temporarily unavailable."
    assert "SECRET_MCP_ERR_321" not in err_out
    assert "RuntimeError" in caplog.text
    assert "SECRET_MCP_ERR_321" not in caplog.text


@pytest.mark.asyncio
async def test_ai_security_headers_middleware_http_https_and_custom_preservation():
    from fastapi import FastAPI, Response
    from fastapi.middleware.cors import CORSMiddleware
    from src.api.security_headers import add_security_headers

    main_source = (AI_ROOT / "src" / "api" / "main.py").read_text(encoding="utf-8")
    cors_idx = main_source.index("add_middleware(\n    CORSMiddleware")
    sec_idx = main_source.index('middleware("http")(add_security_headers)')
    assert sec_idx > cors_idx, "add_security_headers must be registered after CORSMiddleware (Starlette LIFO)"

    test_app = FastAPI()
    test_app.add_middleware(
        CORSMiddleware,
        allow_origins=["http://localhost:3000"],
        allow_credentials=True,
        allow_methods=["*"],
        allow_headers=["*"],
    )
    test_app.middleware("http")(add_security_headers)

    @test_app.get("/health")
    async def health():
        return {"ok": True}

    @test_app.get("/custom")
    async def custom():
        return Response(content="ok", headers={"Content-Security-Policy": "default-src 'none'"})

    transport = httpx.ASGITransport(app=test_app)
    async with httpx.AsyncClient(transport=transport, base_url="http://ai.test") as client:
        http_resp = await client.get("/health")
        assert http_resp.status_code == 200
        assert http_resp.headers["x-content-type-options"] == "nosniff"
        assert http_resp.headers["x-frame-options"] == "DENY"
        assert http_resp.headers["content-security-policy"] == "frame-ancestors 'none'"
        assert http_resp.headers["referrer-policy"] == "no-referrer"
        assert "strict-transport-security" not in http_resp.headers

        https_resp = await client.get("/health", headers={"x-forwarded-proto": "https, http"})
        assert https_resp.status_code == 200
        assert https_resp.headers["strict-transport-security"] == "max-age=31536000; includeSubDomains"

        preflight_resp = await client.options(
            "/health",
            headers={
                "origin": "http://localhost:3000",
                "access-control-request-method": "GET",
                "x-forwarded-proto": "https",
            },
        )
        assert preflight_resp.status_code == 200
        assert preflight_resp.headers["x-content-type-options"] == "nosniff"
        assert preflight_resp.headers["x-frame-options"] == "DENY"
        assert preflight_resp.headers["content-security-policy"] == "frame-ancestors 'none'"
        assert preflight_resp.headers["referrer-policy"] == "no-referrer"
        assert preflight_resp.headers["strict-transport-security"] == "max-age=31536000; includeSubDomains"

        custom_resp = await client.get("/custom", headers={"x-forwarded-proto": "https"})
        assert custom_resp.status_code == 200
        assert custom_resp.headers["content-security-policy"] == "default-src 'none'"
        assert custom_resp.headers["x-frame-options"] == "DENY"
        assert custom_resp.headers["strict-transport-security"] == "max-age=31536000; includeSubDomains"
