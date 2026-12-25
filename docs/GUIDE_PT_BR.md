# Guia Completo — SysPulse (PT-BR)

`syspulse` é uma plataforma real de telemetria e observabilidade Linux em tempo real com três camadas desacopladas:

1. **Agente Nativo em Rust (`agent/syspulse-agent`)** — zero dependências externas, `#![forbid(unsafe_code)]`, leitura direta de `/proc` e `/sys`.
2. **Backend API em C# .NET 9 (`backend/`)** — Minimal API, motor de alertas com máquina de estados, SQLite em modo WAL e streaming SSE.
3. **Console Web em Next.js (`web/`)** — interface técnica de alta densidade com gráficos SVG leves, `tabular-nums` e atualização em tempo real.

---

## Como rodar no Fedora Linux em 1 comando

Na raiz do repositório:

```bash
bash scripts/dev-up.sh
```

O script:
1. Gera uma chave efêmera (`SYSPULSE_API_KEY`) via `openssl rand -hex 24` caso você não tenha definido uma.
2. Compila/inicia a API `.NET 9` em `http://127.0.0.1:5190`.
3. Inicia o console Next.js em `http://127.0.0.1:3190`.
4. Inicia o agente Rust coletando métricas reais do seu Linux (CPU por núcleo, RAM, Swap, NVMe/discos, rede, sensores térmicos).
5. Encerra todos os processos filhos com segurança ao pressionar `Ctrl+C`.

Para editar regras de alerta na UI durante a sessão, copie a chave exibida no startup local (ou exporte `SYSPULSE_API_KEY` antes de rodar o script) e cole no campo de sessão da aba de Alertas.

---

## Pontos técnicos para defender em entrevista

### Por que Rust puro (`std`) no coletor?
- Zero árvore de dependências externas → superfície mínima de supply chain e compilação ultrarrápida.
- `#![forbid(unsafe_code)]` garante segurança de memória estática enquanto lê `/proc` e `/sys`.
- Ring buffer limitado (`VecDeque`) impede vazamento de RAM quando a API cai, drenando amostras em ordem FIFO com backoff exponencial.

### Por que SQLite em modo WAL na API .NET 9?
- `PRAGMA journal_mode=WAL` permite leituras concorrentes (painel/histórico) sem bloquear a ingestão de novas amostras.
- `synchronous=NORMAL` + `busy_timeout=5000` equilibra durabilidade e latência de escrita em disco local.
- Downsampling determinístico na API mantém os gráficos rápidos mesmo em janelas de `6h`.
- `RetentionBackgroundService` remove automaticamente amostras antigas e histórico expirado de alertas resolvidos (`alert_events`) conforme `SYSPULSE_RETENTION_HOURS`, preservando alertas `Firing` ainda ativos sem ressuscitar alertas fantasmas.

### Por que máquina de estados no motor de alertas (`Ok -> Pending -> Firing -> Resolved`)?
- Evita tempestades de alertas falsos por picos passageiros de 1 segundo.
- `ForSeconds` exige violação sustentada antes de disparar `Firing`.
- `CooldownSeconds` evita re-disparo imediato em métricas oscilando perto do limite.

### Por que Server-Sent Events (SSE) em vez de polling ou WebSocket?
- Telemetria é unidirecional (servidor → navegador). SSE roda sobre HTTP padrão, tem reconexão nativa, heartbeat simples (`: ping`) e menos complexidade operacional que WebSocket quando o cliente só envia comandos esporádicos (CRUD de regras via REST).

### Como a segurança foi tratada?
- Comparação em tempo constante (`CryptographicOperations.FixedTimeEquals`) para `X-Api-Key` (rejeitando cabeçalhos duplicados).
- Chave lida apenas de variável de ambiente no agente (nunca via argumento de CLI exposto em `ps`, redigida em `Debug` e validada contra injeção CRLF).
- Validação estrita de enums (`Enum.IsDefined`), timestamps futuros (`<= +5m`), coleções limitadas e taxas não-negativas finitas.
- Queries SQL 100% parametrizadas, corpo máximo de `256 KB`, rate limiting por IP (ingest/leitura), teto de `128` assinantes SSE, headers de segurança na API e no Next.js e containers não-root.
- Auditoria automática com `trufflehog` (0 segredos).
