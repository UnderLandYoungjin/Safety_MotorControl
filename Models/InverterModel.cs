namespace Safety_MotorControl.Models
{
    public static class InverterRegisters
    {
        public const ushort REG_FREQ_SET = 0x0004;
        public const ushort REG_CMD = 0x0005;
        public const ushort REG_STATUS = 0x0008;
        public const ushort REG_FREQ_OUT = 0x0009;
        public const ushort REG_CURR_OUT = 0x000A;
        public const ushort CMD_STOP = 0x0001;
        public const ushort CMD_FWD = 0x0002;
        public const ushort CMD_REV = 0x0004;
    }

    public enum InverterState
    {
        Disconnected,
        Stopped,
        RunningForward,
        RunningReverse,
        Error
    }
}