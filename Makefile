# detached by default; `make up a=1` attaches to the logs
up:
	docker compose up --build $(if $(a),,-d)

down:
	docker compose down

infra:
	docker compose -f docker-compose.infra.yml up --build -d

infra-down:
	docker compose -f docker-compose.infra.yml down

api:
	dotnet watch run --project src/Roaster.Api

consumer:
	dotnet watch run --project src/Roaster.Consumer

editor:
	dotnet watch run --project src/Roaster.Editor

# needs: pip install -r website/requirements.txt
docs:
	mkdocs serve -f website/mkdocs.yml
