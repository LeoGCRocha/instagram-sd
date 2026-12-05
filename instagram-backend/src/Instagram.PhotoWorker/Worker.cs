namespace Instagram.PhotoWorker;

// Placeholder: the SQS consumer loop is implemented by the owner.
internal sealed class Worker : BackgroundService
{
    // Consome o evento de photo.uploaded
    // 1. Se usuário for famoso adiciona no feed dele
    // 2. Caso usuário não famoso, envia para o fan-out.
    // 3. Commita a mensagem.

    // SQS trabalha com sistema de competting consumers similar ao RABBIT MQ
    // Diferente de RABBIT MQ, no SQS a mensagem não sai da fila ela fica invisivel por um tempo, ou seja
    // um eventual timeout não gera requeue já que ela fica na mesma posição.
    // vale ressaltar que o SQS também não possui NACK, ele volta pra fila com TIMEOUT
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {

    }
}
