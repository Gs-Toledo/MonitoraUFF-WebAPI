namespace MonitoraUFF_API.Core.Entities
{
    public class Camera
    {
        public int Id { get; set; }
        public int ZoneminderInstanceId { get; set; }

        // Id do monitor na instância ZoneMinder de origem. Não é a chave primária:
        // duas instâncias diferentes podem ter monitores com o mesmo Id.
        public int ZmMonitorId { get; set; }

        public string Name { get; set; }
        public string? Coordinates { get; set; }
        public string Url { get; set; }
        public bool IsSavingRecords { get; set; }

        // Falso quando o monitor deixou de existir na instância de origem.
        public bool IsActive { get; set; } = true;

        // Propriedade de navegação para a instância do Zoneminder
        public ZoneminderInstance ZoneminderInstance { get; set; }

        // Propriedade de navegação para as gravações
        public ICollection<Recording> Recordings { get; set; } = new List<Recording>();
    }
}
