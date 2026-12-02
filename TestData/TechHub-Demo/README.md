# Isolated TechHub demo

This SQLite database is separate from the normal TechHub database. Start it with `Open-TechHub-Demo.cmd` from the project root. The launcher sets `TECHHUB_DATABASE_PATH` only for that application process.

The file contains a generated administrator and customer account. Their one-time passwords were shown when the database was created and are provided in the Codex conversation. No password text is stored in this directory.

To make another demo database, use a new empty folder named `TechHub-Demo` and run the Release app with `--create-demo-accounts <full-path-to-TechHub-Demo\techhub.db>`. The command refuses to overwrite an existing database.
