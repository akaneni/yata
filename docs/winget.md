# winget

O Yata está no winget como `akaneni.Yata`. Os manifestos ficam em [microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs/tree/master/manifests/a/akaneni/Yata), e cada versão nova entra por um pull request lá, revisado pela Microsoft e pelos moderadores.

## Como funciona

O [`winget.yml`](../.github/workflows/winget.yml) roda sozinho quando o `Release` termina bem:

1. Confere se vale enviar: a versão é estável (`x.y.z`, sem ser rascunho nem pré-release), ainda não está no winget e não tem pull request aberto. Se não valer, ou se faltar o segredo, ele pula com um aviso.
2. O [`tools/winget-manifest.ps1`](../tools/winget-manifest.ps1) parte dos manifestos da versão mais recente no winget e troca só a versão, o instalador, o hash, a data e o link das novidades. As descrições em inglês e português continuam como estão lá. O instalador é sempre o `Yata-Setup-x.y.z.exe`, conferido com o `SHA256SUMS.txt`, e nunca a cópia `Yata-Setup.exe`, que serve para contar os downloads do site.
3. O [wingetcreate](https://github.com/microsoft/winget-create), da Microsoft, valida os manifestos e abre o pull request a partir do fork do dono do token.

É uma execução separada da release: se falhar, a release continua publicada. Ele não usa `on: release` porque releases criadas com o `GITHUB_TOKEN` não disparam esse evento.

**Enviar à mão:** Actions → winget → Run workflow, na `main`, com a versão (por exemplo, `0.10.0`).

**Mudar a descrição ou as tags:** faça isso uma vez, num pull request seu no winget-pkgs. As versões seguintes partem dela.

## Configuração (uma vez)

1. **Fork**: é preciso ter um fork de `microsoft/winget-pkgs` na mesma conta do token. O `akaneni/winget-pkgs` já existe; abra-o e clique em **Sync fork** antes do primeiro envio.
2. **Ambiente**: em `akaneni/yata`, Settings → Environments → New environment, com o nome `winget`. Em *Deployment branches and tags*, escolha *Selected branches and tags* e adicione só a `main`. Assim, um workflow de outra branch não consegue ler o token.
3. **Token**: GitHub → Settings → Developer settings → Personal access tokens → **Tokens (classic)** → Generate new token (classic).
   - Escopo: só **`public_repo`**. Os tokens *fine-grained* não servem: o GitHub não deixa que abram pull request num repositório de outra organização ([winget-create#595](https://github.com/microsoft/winget-create/issues/595)).
   - Validade: 90 dias. O GitHub avisa por e-mail antes de vencer.
4. **Segredo**: dentro do ambiente `winget`, Add environment secret, com o nome `WINGET_TOKEN`. Não crie como segredo do repositório.

O `public_repo` dá escrita em **todos** os repositórios públicos da conta, inclusive este. Para reduzir o risco, o token pode ser de uma conta separada, só para isso, com o próprio fork do winget-pkgs e o [CLA da Microsoft](https://cla.opensource.microsoft.com) aceito. O workflow não muda.

## Se falhar

- **Token vencido ou revogado**: gere outro, troque o `WINGET_TOKEN` e rode à mão.
- **Fork atrasado**: sem o escopo `workflow`, o GitHub pode recusar a sincronização automática do fork quando a Microsoft mexe nos workflows do winget-pkgs. Clique em **Sync fork** no fork e rode à mão. É melhor do que dar o escopo `workflow` ao token.
- **Pull request recusado ou parado no winget-pkgs**: responda lá; o workflow não acompanha a revisão.
