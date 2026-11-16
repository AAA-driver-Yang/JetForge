using System;

namespace JetForge.Core
{
    /// <summary>
    /// 只是一组数，不引 UnityEngine —— 这样命令行回归（net10，没有 Unity）也能算它。
    /// </summary>
    public struct Vec3
    {
        public double X, Y, Z;

        public Vec3(double x, double y, double z) { X = x; Y = y; Z = z; }

        public static readonly Vec3 Zero = new Vec3(0.0, 0.0, 0.0);

        public double Length { get { return Math.Sqrt(X * X + Y * Y + Z * Z); } }

        public Vec3 Normalized
        {
            get
            {
                double l = Length;
                if (l < 1e-12) return Zero;
                return new Vec3(X / l, Y / l, Z / l);
            }
        }

        public static Vec3 operator +(Vec3 a, Vec3 b) { return new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z); }
        public static Vec3 operator -(Vec3 a, Vec3 b) { return new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z); }
        public static Vec3 operator *(Vec3 a, double k) { return new Vec3(a.X * k, a.Y * k, a.Z * k); }

        public static double Dot(Vec3 a, Vec3 b) { return a.X * b.X + a.Y * b.Y + a.Z * b.Z; }

        public static Vec3 Cross(Vec3 a, Vec3 b)
        {
            return new Vec3(a.Y * b.Z - a.Z * b.Y,
                            a.Z * b.X - a.X * b.Z,
                            a.X * b.Y - a.Y * b.X);
        }

        public override string ToString()
        {
            return string.Format("{0:F3}/{1:F3}/{2:F3}", X, Y, Z);
        }
    }

    /// <summary>
    /// 矢量喷口的几何：给定"推力轴、力作用点、控制轴、指令"，解出该往哪边偏、偏多少度。
    ///
    /// 为什么不直接抄原版 ModuleGimbal 的正负号：那套是针对它自己的
    /// gimbalTransform 和本地坐标系写的，我们的施力体是自己造的、喷口在 -Y、
    /// 零件还可能被旋转 180° 装在机尾。抄正负号会在"倒装"的零件上反向。
    ///
    /// 这里用的是力学的定义：
    ///     力矩 τ = r × F
    /// 想让飞行器绕 τ̂ 转，就得让侧向力 F 满足 r × F ∝ τ̂。
    /// 当 F ⟂ r 时，F̂ = τ̂ × r̂（因为 r̂ × (τ̂ × r̂) = τ̂）。
    /// 这样倒装、侧装、任意安装角都自动对，正负号不需要猜。
    /// </summary>
    public static class ThrustVector
    {
        /// <summary>控制指令为正时对应的力矩方向要不要取反。真机可调，留一个开关。</summary>
        public static bool InvertPitch = false;
        public static bool InvertYaw = false;

        /// <summary>
        /// 偏转后的推力方向（单位向量）。
        /// </summary>
        /// <param name="thrustAxis">当前推力方向（已含安装角），单位向量。</param>
        /// <param name="r">力作用点相对质心的位置。</param>
        /// <param name="pitchAxis">俯仰力矩轴（一般是飞控参考系的 right）。</param>
        /// <param name="yawAxis">偏航力矩轴（一般是飞控参考系的 up）。</param>
        /// <param name="pitch">俯仰指令 -1~1。</param>
        /// <param name="yaw">偏航指令 -1~1。</param>
        /// <param name="maxDeg">最大偏转角（度）。</param>
        public static Vec3 Direction(Vec3 thrustAxis, Vec3 r, Vec3 pitchAxis, Vec3 yawAxis,
                                     double pitch, double yaw, double maxDeg, out double angleDeg)
        {
            angleDeg = 0.0;
            Vec3 axis = thrustAxis.Normalized;
            if (axis.Length < 0.5)
            {
                angleDeg = 0.0;
                return thrustAxis;
            }
            if (maxDeg <= 0.0) return axis;

            if (InvertPitch) pitch = -pitch;
            if (InvertYaw) yaw = -yaw;
            if (pitch > 1.0) pitch = 1.0;
            if (pitch < -1.0) pitch = -1.0;
            if (yaw > 1.0) yaw = 1.0;
            if (yaw < -1.0) yaw = -1.0;

            double mag = Math.Sqrt(pitch * pitch + yaw * yaw);
            if (mag < 1e-4)
            {
                angleDeg = 0.0;
                return axis;
            }
            // 指令超过 1 时按合向量截断，不要出现"斜着推比正着推偏得多"
            if (mag > 1.0) { pitch /= mag; yaw /= mag; mag = 1.0; }

            // 想要的力矩方向。
            //
            // **俯仰要带负号**：KSP 里 `ctrlState.pitch` 为正 = 抬头（按 S）。而 Unity
            // 绕机体系 +X（right）正转是把机头压下去（`Quaternion.Euler(+θ,0,0)` 让
            // forward 转向 -up）。所以"抬头"对应的力矩是 **-right**。
            // 第一版这里写的是 `pitchAxis * pitch`，玩家报的"矢量喷口控制方向反了"
            // 就是它——力偏了、花瓣也偏了，但整机往反方向转。
            //
            // 偏航不带负号：`ctrlState.yaw` 为正 = 右偏，绕 +up 正转让 forward 转向 +right，
            // 正好是右偏。两轴不对称这件事记在这里，别再"统一乘个 -1"。
            Vec3 tau = (pitchAxis.Normalized * (-pitch) + yawAxis.Normalized * yaw).Normalized;
            if (tau.Length < 0.5)
            {
                angleDeg = 0.0;
                return axis;
            }

            // 力臂就是 r 本身，**不要**先把 r 里平行于推力轴的分量减掉。
            // 第一版减了，结果最常见的装机（喷口在中轴线上、质心也在中轴线上）里
            // r 与推力轴平行、rPerp 变成零，直接掉进兜底分支：力确实偏了 15°，
            // 但力矩方向是错的——测试里三条"力矩同号"全红。
            // 平行于轴线的那一段正是侧向力的力臂，减掉等于把杠杆锯了。
            if (r.Length < 1e-6)
            {
                // 发动机正好装在质心上：没有力臂，偏转只产生平移与滚转，
                // 按指令方向直接偏，别返回"不偏"。
                Vec3 fb = (tau - axis * Vec3.Dot(tau, axis)).Normalized;
                if (fb.Length < 0.5) { angleDeg = 0.0; return axis; }
                angleDeg = maxDeg * mag;
                return Tilt(axis, fb, angleDeg * Math.PI / 180.0);
            }

            // 侧向力方向：F̂ = τ̂ × r̂，于是 r × F ∝ τ̂。
            // 再把 F̂ 投到"垂直于推力轴"的平面上：喷口只能把气流往横向掰，
            // 不能凭空多出一股沿轴的气流。
            Vec3 fhat = Vec3.Cross(tau, r.Normalized);
            Vec3 lat = (fhat - axis * Vec3.Dot(fhat, axis)).Normalized;
            if (lat.Length < 0.5)
            {
                angleDeg = 0.0;
                return axis;
            }

            angleDeg = maxDeg * mag;
            return Tilt(axis, lat, angleDeg * Math.PI / 180.0);
        }

        /// <summary>把 axis 朝 lat 方向倾斜 angle（弧度）。</summary>
        private static Vec3 Tilt(Vec3 axis, Vec3 lat, double angle)
        {
            return (axis * Math.Cos(angle) + lat * Math.Sin(angle)).Normalized;
        }

        /// <summary>
        /// 给日志/自检用的一句话。d 是偏转前后方向的夹角（度）。
        /// </summary>
        public static string Describe(Vec3 before, Vec3 after, Vec3 r, Vec3 pitchAxis, Vec3 yawAxis)
        {
            Vec3 b = before.Normalized;
            Vec3 a = after.Normalized;
            double cos = Math.Max(-1.0, Math.Min(1.0, Vec3.Dot(b, a)));
            double deg = Math.Acos(cos) * 180.0 / Math.PI;
            Vec3 f = a;                     // 推力方向即力方向
            Vec3 tau = Vec3.Cross(r, f);    // 实际产生的力矩
            return string.Format("偏转 {0:F2}°｜推力 {1}｜力矩 {2}",
                                 deg, a.ToString(), tau.ToString());
        }
    }
}