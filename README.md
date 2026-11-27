# MonitoraUFF-API

Serviço de integração entre a interface do MonitoraUFF e várias instâncias ZoneMinder
independentes. É o único componente que conhece endereços e credenciais das instâncias:
a interface se autentica neste serviço e recebe dele câmeras, gravações e vídeo.

## Como funciona

- **Cadastro de instâncias** (`/api/zoneminder-instances`): URL, usuário e senha de cada
  ZoneMinder. Ao cadastrar ou editar uma instância, suas câmeras são importadas.
- **Câmeras** (`/api/cameras/all`, `/api/cameras/{id}`): importadas de `api/monitors.json`
  de cada instância. A câmera tem um `Id` próprio e guarda o `ZmMonitorId` da instância de
  origem, de modo que duas instâncias podem ter monitores com o mesmo número.
- **Catálogo de gravações**: metadados dos eventos encerrados e com vídeo, replicados das
  instâncias por busca periódica (`Sync:IntervalMinutes`, padrão 15 min) e sob demanda.
- **Busca** (`/api/recordings/instance/{instanceId}/camera/{cameraId}?from=&to=`): sincroniza
  o intervalo com a instância e responde a partir do catálogo. Se a instância estiver fora,
  responde com o que já estava catalogado e `instanceReachable: false`.
- **Vídeo** (`/api/media/video`, `/api/media/live`): o backend repassa o MP4 (com suporte a
  `Range`) e o MJPEG ao vivo. O navegador recebe links assinados e temporários
  (`Media:LinkLifetimeMinutes`, padrão 60 min), nunca o token de sessão nem o da instância.
- **Exportação** (`POST /api/export/zip`): um ZIP com as gravações de várias câmeras, de
  instâncias diferentes, organizado em pastas por câmera. Cada vídeo é copiado em fluxo da
  instância para um arquivo temporário e depois para o ZIP, escrito direto na resposta; a
  memória usada não cresce com o volume exportado. Os downloads simultâneos por instância
  são limitados (`Export:MaxConcurrentDownloadsPerInstance`).

### Tokens do ZoneMinder

O serviço faz login uma vez por instância, guarda o `access_token` e o renova com o
`refresh_token` quando faltam menos de 5 minutos para expirar. Se a instância recusar o
token (HTTP 401), renova e tenta de novo uma vez. Usuário e senha só são reenviados quando
o `refresh_token` expira. A instância precisa do ZoneMinder 1.34 ou posterior, com
`OPT_USE_API` ativo e `AUTH_HASH_SECRET` preenchido.

## Configuração

1. Banco: ajuste `ConnectionStrings:DefaultConnection` e aplique as migrations:
   `dotnet ef database update`.
2. Operadores: gere o hash da senha e guarde-o fora do repositório:

   ```bash
   dotnet run -- hash-password "senha-do-operador"
   dotnet user-secrets set "Auth:Users:0:UserName" "operador"
   dotnet user-secrets set "Auth:Users:0:PasswordHash" "pbkdf2-sha256$..."
   ```

   Em produção, use variáveis de ambiente (`Auth__Users__0__UserName`, ...).
3. CORS: inclua a origem da interface em `Cors:AllowedOrigins`.
4. Chaves de proteção: defina `DataProtection:KeysDirectory` com um diretório persistente
   (por exemplo, um volume do Docker). Sem isso, reiniciar o serviço invalida as sessões.

## Limitações conhecidas

- A senha de cada instância fica sem cifragem no banco. O serviço precisa do valor
  original para se autenticar, então ela não pode virar hash; a proteção adequada é cifrá-la
  com uma chave mantida fora do banco.
- Há um único perfil de operador e não há registro de quem acessou quais gravações.
- Gravações apagadas pela retenção da instância continuam no catálogo; o download delas
  falha e a exportação as ignora.
