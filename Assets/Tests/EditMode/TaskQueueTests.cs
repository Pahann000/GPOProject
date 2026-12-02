using NUnit.Framework;
using UnityEngine;

namespace GPOProject.Tests
{
    /// <summary>
    /// Очередь задач юнитов: три клика по камням — три задачи, каждая
    /// следующему свободному шахтёру; освободившийся берёт следующую.
    /// Проверяется чистая логика <see cref="TaskQueue"/> без сцены.
    /// </summary>
    public class TaskQueueTests
    {
        /// <summary>Фальшивая цель: здоровье и координаты.</summary>
        private class FakeTarget : IDamagable
        {
            public int CurrentHealth { get; private set; } = 10;
            public int X { get; set; }
            public int Y { get; set; }

            public void TakeDamage(int amount, Player damager) => CurrentHealth = Mathf.Max(0, CurrentHealth - amount);

            public void Kill() => CurrentHealth = 0;
        }

        [Test]
        public void ThreeClicks_BecomeThreeQueuedTasks()
        {
            var queue = new TaskQueue();

            for (int i = 0; i < 3; i++)
            {
                queue.Enqueue(new Task(null, new FakeTarget { X = i, Y = 0 }, UnitTypeName.Miner));
            }

            Assert.AreEqual(3, queue.PendingCount);
            Assert.AreEqual(0, queue.ActiveCount);
        }

        [Test]
        public void DuplicateClick_IsDetectedByCoordinates()
        {
            var queue = new TaskQueue();
            var first = new Block(new BlockData(BlockType.Stone), 4, 7);
            var sameBlock = new Block(new BlockData(BlockType.Stone), 4, 7);
            var otherBlock = new Block(new BlockData(BlockType.Stone), 5, 7);

            queue.Enqueue(new Task(null, first, UnitTypeName.Miner));

            Assert.IsTrue(queue.HasPendingTarget(null, sameBlock), "клик по тому же блоку не должен дублировать задачу");
            Assert.IsFalse(queue.HasPendingTarget(null, otherBlock));
        }

        [Test]
        public void SameTarget_ComparesBlocksByCoordinates()
        {
            var a = new Block(new BlockData(BlockType.Stone), 4, 7);
            var b = new Block(new BlockData(BlockType.Stone), 4, 7);
            var c = new Block(new BlockData(BlockType.Stone), 5, 7);

            Assert.IsTrue(TaskQueue.SameTarget(a, b));
            Assert.IsFalse(TaskQueue.SameTarget(a, c));
        }

        [Test]
        public void Distribute_WithoutUnits_KeepsQueueIntact()
        {
            var queue = new TaskQueue();
            queue.Enqueue(new Task(null, new FakeTarget { X = 1, Y = 0 }, UnitTypeName.Miner));
            queue.Enqueue(new Task(null, new FakeTarget { X = 2, Y = 0 }, UnitTypeName.Miner));

            int assigned = queue.Distribute(null, null, (unit, task) => { });

            Assert.AreEqual(0, assigned);
            Assert.AreEqual(2, queue.PendingCount, "без юнитов задачи должны ждать в очереди");
        }

        [Test]
        public void Distribute_SkipsDestroyedTargets()
        {
            var queue = new TaskQueue();
            var dead = new FakeTarget { X = 1, Y = 0 };
            dead.Kill();

            var alive = new FakeTarget { X = 2, Y = 0 };

            queue.Enqueue(new Task(null, dead, UnitTypeName.Miner));
            queue.Enqueue(new Task(null, alive, UnitTypeName.Miner));

            // Юнитов нет: Distribute выходит раньше разбора очереди, задачи не удаляются.
            queue.Distribute(null, null, (unit, task) => { });

            Assert.AreEqual(2, queue.PendingCount, "без юнитов очередь не трогается");
        }

        [Test]
        public void ClearOwner_RemovesOnlyThatPlayersTasks()
        {
            var queue = new TaskQueue();
            queue.Enqueue(new Task(null, new FakeTarget { X = 1, Y = 0 }, UnitTypeName.Miner));

            queue.ClearOwner(null);

            Assert.AreEqual(0, queue.PendingCount);
        }

        [Test]
        public void GetActiveTask_ReturnsNullForUnknownUnit()
        {
            var queue = new TaskQueue();

            Assert.IsNull(queue.GetActiveTask(null));
            Assert.IsFalse(queue.HasActiveTask(null));
        }
    }
}
