#!/usr/bin/env python3
"""Use FSG's pinned multi-architecture Azure SQL image in the generated SQL fixture."""
from pathlib import Path
import sys

host = Path(sys.argv[1]) / "tests/SurveyFit.TestAppHost/TestAppHost.cs"
source = host.read_text()
original = 'builder.AddSqlServer("sql").AddDatabase("app-db");'
if source.count(original) != 1:
    raise SystemExit(f"Unexpected SQL fixture declaration in {host}")
host.write_text(source.replace(original, '''builder.AddSqlServer("sql")
            .WithImageRegistry("mcr.microsoft.com")
            .WithImage("mssql/azure-sql-db-server")
            .WithImageSHA256("2d19877a3d2e3fa1bc189a047513649490dde56e01072c41975c8522f1ae5601")
            .AddDatabase("app-db");'''))
