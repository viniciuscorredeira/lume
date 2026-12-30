using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Security.AccessControl;
using System.Threading;

// Temperatura do processador, lida do que o sensor (CpuSensor) publica. O widget só lê: não precisa de administrador.
static class CpuTemp
{
    public const string Channel = "Global\\Lume.CpuTemp";
    public const string Asking = "Global\\Lume.CpuTemp.Ask"; // quem quer a temperatura avisa por aqui; sem pedidos, o sensor dorme
    public const int Length = 16; // graus (double) e hora da leitura (ticks UTC)

    // O sensor está aberto, mesmo que ainda não tenha uma leitura.
    public static bool Running
    {
        get
        {
            try { using (MemoryMappedFile.OpenExisting(Channel, MemoryMappedFileRights.Read)) return true; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }

    static void Ask()
    {
        try { using (var e = EventWaitHandle.OpenExisting(Asking, EventWaitHandleRights.Modify)) e.Set(); }
        catch (WaitHandleCannotBeOpenedException) { } // sensor fechado
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    // Em graus Celsius; 0 se o sensor não estiver ligado ou tiver parado.
    public static double Read()
    {
        Ask();
        try
        {
            using (var map = MemoryMappedFile.OpenExisting(Channel, MemoryMappedFileRights.Read))
            using (var view = map.CreateViewAccessor(0, Length, MemoryMappedFileAccess.Read))
            {
                double c = view.ReadDouble(0), age = (DateTime.UtcNow.Ticks - view.ReadInt64(8)) / (double)TimeSpan.TicksPerSecond;
                return age > -60 && age < 15 && c > 0 && c < 150 ? c : 0;
            }
        }
        catch (IOException) { return 0; }
        catch (UnauthorizedAccessException) { return 0; }
    }
}
